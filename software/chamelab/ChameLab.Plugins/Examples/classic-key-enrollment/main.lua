local function validate_seconds(capture_seconds, trial_seconds)
    assert(capture_seconds >= 5 and capture_seconds <= 120,
        "Choose a capture duration from 5 to 120 seconds.")
    assert(trial_seconds >= 1 and trial_seconds <= 1800,
        "Choose a combination trial timeout from 1 to 1800 seconds.")
end

local function random_uid()
    local bytes
    repeat
        bytes = chamelab.bytes.random(4)
    until bytes[1] ~= 0x88
    return chamelab.bytes.to_hex(bytes)
end

local function unique_keys(keys)
    local seen = {}
    local result = {}
    for _, key in ipairs(keys) do
        if not seen[key.key] then
            seen[key.key] = true
            result[#result + 1] = key.key
        end
    end
    return result
end

local function first_key_per_position(keys)
    local seen = {}
    local result = {}
    for _, key in ipairs(keys) do
        local position = key.sector .. ":" .. key.key_type
        if not seen[position] then
            seen[position] = true
            result[#result + 1] = key
        end
    end
    return result
end

local function build_combinations(keys)
    local axes = {}
    local seen_axes = {}
    local seen_keys = {}

    for _, key in ipairs(keys) do
        local position = key.sector .. ":" .. key.key_type
        if not seen_axes[position] then
            seen_axes[position] = true
            axes[#axes + 1] = { sector = key.sector, key_type = key.key_type, keys = {} }
        end
        for _, axis in ipairs(axes) do
            if axis.sector == key.sector and axis.key_type == key.key_type then
                local key_id = position .. ":" .. key.key
                if not seen_keys[key_id] then
                    seen_keys[key_id] = true
                    axis.keys[#axis.keys + 1] = key.key
                end
                break
            end
        end
    end

    table.sort(axes, function(a, b)
        if a.sector ~= b.sector then return a.sector < b.sector end
        return a.key_type < b.key_type
    end)
    for _, axis in ipairs(axes) do
        table.sort(axis.keys)
    end

    local combinations = {}
    local selected = {}
    local function emit(index)
        if index > #axes then
            if #combinations >= 256 then return end
            local result = {}
            for i, axis in ipairs(axes) do
                result[#result + 1] = {
                    sector = axis.sector,
                    key_type = axis.key_type,
                    key = selected[i],
                }
            end
            combinations[#combinations + 1] = result
            return
        end
        for _, key in ipairs(axes[index].keys) do
            selected[index] = key
            emit(index + 1)
        end
    end
    if #axes > 0 then emit(1) end
    return combinations
end

local function combination_text(combination)
    local rows = {}
    for _, key in ipairs(combination) do
        rows[#rows + 1] = "S" .. string.format("%02d", key.sector)
            .. " " .. key.key_type .. "  " .. key.key
    end
    return table.concat(rows, "\n")
end

local function recovered_key_text(keys)
    local rows = {}
    local seen = {}
    for _, key in ipairs(keys) do
        local row = "S" .. string.format("%02d", key.sector) .. " " .. key.key_type .. "  " .. key.key
        if not seen[row] then
            seen[row] = true
            rows[#rows + 1] = row
        end
    end
    return table.concat(rows, "\n")
end

local function trial_manual(combinations)
    assert(#combinations > 0, "No key combinations to trial.")
    assert(#combinations <= 256, "More than 256 combinations; reduce candidate keys before manual selection.")

    local index = 1
    while true do
        chamelab.mifare.trial(combinations[index])
        local action = chamelab.ui.choose(
            "[3/4] Combination " .. index .. " / " .. #combinations,
            combination_text(combinations[index]) .. "\n\nRemove and tap the card to test the applied combination.",
            {
                { id = "previous", label = "← Previous", description = "Show and apply the previous combination." },
                { id = "next", label = "Next →", description = "Show and apply the next combination." },
                { id = "finish", label = "✓ Finish", description = "Confirm this combination and continue." },
            },
            { presentation = "pills", default = "next" })
        if action == nil then return nil end
        if action == "previous" then
            index = index - 1
            if index < 1 then index = #combinations end
        elseif action == "next" then
            index = index + 1
            if index > #combinations then index = 1 end
        else
            return { succeeded = true, index = index, total = #combinations }
        end
    end
end

local function recover(uid, slot, capture_status)
    assert(capture_status.ready_groups > 0,
        "No recoverable pair was captured. Present the Chameleon to the reader at least twice during collection.")
    local keys = chamelab.ui.progress("[3/4] Recover keys", "Calculating MIFARE Classic keys from reader nonce captures...",
        function(report)
            return chamelab.mifare.recover()
        end)
    assert(#keys > 0, "No keys matched the captured authentications.")
    return { uid = uid, slot = slot, nonces = capture_status.nonces, recovered_keys = keys }
end

local function trial_and_save(uid, slot, capture_status, trial_seconds, card_name)
    local recovered = recover(uid, slot, capture_status)
    local key_text = recovered_key_text(recovered.recovered_keys)
    chamelab.ui.message("[2/4] Recovered keys",
        "Unique recovered keys:\n" .. key_text)

    local trial_mode = chamelab.ui.choose("[3/4] Combination mode",
        "Choose how to move between key combinations.",
        {
            { id = "manual", label = "Manual", description = "Use Previous / Next / Finish controls." },
            { id = "auto", label = "Automatic", description = "Advance after clear-field reader taps." },
        },
        { presentation = "pills", default = "manual" })
    if trial_mode == nil then
        return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
    end

    local trial
    if trial_mode == "manual" then
        local combinations = build_combinations(recovered.recovered_keys)
        trial = trial_manual(combinations)
        if trial == nil then
            return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
        end
    else
        trial = chamelab.ui.trial_combinations(recovered.recovered_keys, {
            timeout_seconds = trial_seconds,
            title = "[3/4] Automatic key combinations",
            message = "Remove the Chameleon between reader taps. Automatic advancement advances after clear-field tap events.",
        })
    end
    if not trial.succeeded then
        return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
    end

    local destination = chamelab.ui.choose("[4/4] Save the winning enrollment",
        "Choose where to keep the confirmed combination.",
        {
            { id = "slot", label = "Write to slot", description = "Leave the confirmed combination in the selected emulator slot." },
            { id = "library", label = "Save to card library", description = "Save the read-back image and remember the confirmed Known card keys." },
            { id = "blank", label = "Write to a blank card", description = "Save the result, then open the shared card writing dialog for a blank or writable tag." },
            { id = "slot_library", label = "Keep in slot and save to library", description = "Keep the confirmed combination in the emulator slot and save the read-back card." },
            { id = "slot_blank", label = "Keep in slot and write to blank card", description = "Keep the slot combination and open the shared card writing dialog." },
            { id = "slot_library_blank", label = "Save everywhere", description = "Keep in slot, save to the card library, and open the shared writing dialog." },
        },
        { presentation = "radio", default = "library" })
    if destination == nil then
        return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
    end

    local save_library = destination == "library"
        or destination == "slot_library"
        or destination == "slot_library_blank"
    local write_blank = destination == "blank"
        or destination == "slot_blank"
        or destination == "slot_library_blank"

    if save_library or write_blank then
        if card_name == nil or card_name == "" then
            card_name = chamelab.ui.input("[4/4] Saved card name",
                "Name for the winning card and key dictionary.",
                "Classic enrollment " .. uid)
            if card_name == nil then
                return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
            end
            card_name = string.gsub(card_name, "^%s+", "")
            card_name = string.gsub(card_name, "%s+$", "")
            assert(card_name ~= "" and #card_name <= 100, "Card names must contain 1-100 characters.")
        end
    end

    if not save_library and not write_blank then
        chamelab.log("Confirmed combination remains in HF slot " .. slot .. ".")
        return {
            succeeded = true,
            destination = "slot",
            uid = uid,
            card_id = nil,
            slot = slot,
            trial_index = trial.index,
            trial_total = trial.total,
            recovered_keys = recovered.recovered_keys,
        }
    end

    local commit = chamelab.ui.progress("Save enrollment", "Reading back the winning image and saving the card...",
        function(report)
            return chamelab.mifare.commit(card_name)
        end)

    local confirmed_keys = {}
    for _, key in ipairs(commit.keys) do
        confirmed_keys[#confirmed_keys + 1] = key
    end
    local dictionary_name = card_name .. " keys"
    local dictionary = chamelab.dictionaries.save({
        name = dictionary_name,
        keys = unique_keys(recovered.recovered_keys),
    })
    chamelab.log("Saved card " .. card_name .. " and " .. commit.saved_records .. " Known card key records.")
    chamelab.log("Created dictionary " .. dictionary_name .. " (" .. dictionary .. ").")

    if destination == "blank" or destination == "slot_blank" or destination == "slot_library_blank" then
        chamelab.ui.write_card(commit.card_id)
    end

    return {
        succeeded = true,
        destination = destination,
        uid = commit.uid,
        card_id = commit.card_id,
        slot = slot,
        trial_index = trial.index,
        trial_total = trial.total,
        recovered_keys = recovered.recovered_keys,
        confirmed_keys = confirmed_keys,
        dictionary_id = dictionary,
    }
end

local function prepare(uid, slot)
    chamelab.ui.progress("Prepare MFC1K", "Uploading UID " .. uid .. " to HF slot " .. slot .. "...",
        function(report)
            chamelab.mifare.prepare_1k(slot, uid, { uid_in_block1 = true })
        end)
end

local function collect(capture_seconds)
    return chamelab.ui.collect_nonces({
        timeout_seconds = capture_seconds,
        title = "[2/4] Collect reader nonces",
        message = "Present the Chameleon to the reader repeatedly and remove it from the RF field between taps.",
    })
end

return {
    enroll = function(args)
        assert(chamelab.ui and chamelab.ui.available,
            "This action needs plugin dialogs. Use enroll_batch in a noninteractive host.")
        validate_seconds(args.capture_seconds, args.trial_seconds)

        local slot_choices = {}
        for index = 1, 8 do
            slot_choices[#slot_choices + 1] = {
                id = tostring(index),
                label = "Slot " .. index,
            }
        end
        local slot_text = chamelab.ui.choose("[1/4] Setup",
            "Select the HF slot to replace with a blank MIFARE Classic 1K image.",
            slot_choices,
            { presentation = "dropdown", default = "1" })
        if slot_text == nil then return { cancelled = true } end
        local slot = tonumber(slot_text)

        local uid_choice = chamelab.ui.choose("[1/4] Setup: choose enrollment UID",
            "Generate a random UID, enter a UID manually, or copy it from a saved MIFARE Classic card.",
            {
                { id = "random", label = "Generate random UID", description = "Generate a new 4-byte UID with a button." },
                { id = "manual", label = "Enter UID manually" },
                { id = "saved", label = "Saved MIFARE Classic card" },
            },
            { presentation = "radio", default = "random" })
        if uid_choice == nil then return { cancelled = true } end

        local uid = random_uid()
        if uid_choice == "random" then
            if not chamelab.ui.confirm("[1/4] Setup: generate random UID",
                "Generate a new 4-byte UID now. The generated value can be reviewed before slot upload.") then
                return { cancelled = true }
            end
            uid = random_uid()
        elseif uid_choice == "manual" then
            local manual_uid = chamelab.ui.input("[1/4] Setup: enter MIFARE Classic UID",
                "4-byte UID in hexadecimal (8 characters)", uid)
            if manual_uid == nil then return { cancelled = true } end
            manual_uid = string.gsub(manual_uid, "^%s+", "")
            manual_uid = string.gsub(manual_uid, "%s+$", "")
            manual_uid = string.gsub(manual_uid, "%s+", "")
            assert(#manual_uid == 8, "Enter exactly 8 hexadecimal characters for a 4-byte UID.")
            assert(string.match(manual_uid, "^[0-9A-Fa-f]+$") ~= nil,
                "UID must contain hexadecimal characters 0-9 and A-F only.")
            uid = string.upper(manual_uid)
            if uid:sub(1, 2) == "88" then
                assert(false, "UID starting with 88 is reserved for 7-byte UID emulation.")
            end
        elseif uid_choice == "saved" then
            local card = chamelab.ui.select_card({
                title = "[1/4] Setup: choose saved card",
                message = "Only the UID is copied into the generated enrollment image.",
                tag = "Mifare1024",
            })
            if card == nil then return { cancelled = true } end
            uid = card.uid
        end

        if not chamelab.ui.confirm("[1/4] Setup: replace HF card?",
            "Replace HF slot " .. slot .. " with UID " .. uid
                .. "? The selected LF card is kept; the generated image remains in the slot after capture.") then
            return { cancelled = true }
        end

        if not chamelab.ui.confirm("[2/4] Collect: start",
            "UID " .. uid .. " is ready in HF slot " .. slot
                .. ". Start collection of reader authentications now?") then
            return { cancelled = true }
        end

        prepare(uid, slot)
        local capture_status = collect(args.capture_seconds)
        local result = trial_and_save(uid, slot, capture_status, args.trial_seconds, nil)
        if result.succeeded then
            local next_action = chamelab.ui.choose("[4/4] Enrollment complete",
                "The confirmed combination is complete. Finish the action, then press Run again to start from slot selection.",
                {
                    { id = "restart", label = "Start over", description = "Finish now; Run again starts from slot selection." },
                    { id = "exit", label = "Exit", description = "Finish and close this enrollment." },
                },
                { presentation = "radio", default = "restart" })
            if next_action == "restart" then
                chamelab.log("Restarting Classic key enrollment.")
                result.restart_requested = true
            else
                result.finish_requested = true
            end
        end
        return result
    end,

    enroll_batch = function(args)
        assert(args.slot >= 1 and args.slot <= 8, "Choose a slot from 1 to 8.")
        validate_seconds(args.capture_seconds, args.trial_seconds)
        assert(args.card_name ~= nil and args.card_name ~= "" and #args.card_name <= 100,
            "Card names must contain 1-100 characters.")
        assert(args.destination == "slot" or args.destination == "library" or args.destination == "blank"
            or args.destination == "slot_library" or args.destination == "slot_blank"
            or args.destination == "slot_library_blank",
            "Choose destination: slot, library, blank, slot_library, slot_blank, or slot_library_blank.")
        if args.destination == "blank" or args.destination == "slot_blank" or args.destination == "slot_library_blank" then
            assert(chamelab.ui and chamelab.ui.available,
                "The blank destination needs the Enrollment wizard; batch mode cannot open a card-writing dialog.")
        end
        local uid = chamelab.bytes.to_hex(args.uid)
        chamelab.log("Uploading UID " .. uid .. " to HF slot " .. args.slot .. ".")
        prepare(uid, args.slot)
        chamelab.log("Present the Chameleon to the reader repeatedly, removing it from the RF field between taps.")
        local capture_status
        if chamelab.ui and chamelab.ui.available then
            capture_status = collect(args.capture_seconds)
        else
            local deadline = chamelab.elapsed_ms() + args.capture_seconds * 1000
            repeat
                capture_status = chamelab.mifare.poll()
                chamelab.log(capture_status.nonces .. " authentications, "
                    .. capture_status.ready_groups .. " recoverable groups.")
                local remaining = deadline - chamelab.elapsed_ms()
                if remaining > 0 then chamelab.sleep(math.min(1000, remaining)) end
            until chamelab.elapsed_ms() >= deadline
            capture_status = chamelab.mifare.poll()
        end
        if chamelab.ui and chamelab.ui.available then
            local recovered = recover(uid, args.slot, capture_status)
            local trial_keys = first_key_per_position(recovered.recovered_keys)
            chamelab.mifare.trial(trial_keys)
            local destination = args.destination
            if destination == "slot" then
                chamelab.log("Confirmed combination remains in HF slot " .. args.slot .. ".")
                return {
                    succeeded = true,
                    destination = "slot",
                    uid = uid,
                    slot = args.slot,
                    recovered_keys = recovered.recovered_keys,
                    confirmed_keys = trial_keys,
                }
            end
            local commit = chamelab.mifare.commit(args.card_name)
            local dictionary = chamelab.dictionaries.save({
                name = args.card_name .. " keys",
                keys = unique_keys(recovered.recovered_keys),
            })
            if destination == "blank" or destination == "slot_blank" or destination == "slot_library_blank" then
                chamelab.ui.write_card(commit.card_id)
            end
            return {
                succeeded = true,
                destination = destination,
                uid = commit.uid,
                card_id = commit.card_id,
                slot = args.slot,
                recovered_keys = recovered.recovered_keys,
                confirmed_keys = commit.keys,
                dictionary_id = dictionary,
            }
        end

        local recovered = recover(uid, args.slot, capture_status)
        local trial_keys = first_key_per_position(recovered.recovered_keys)
        chamelab.mifare.trial(trial_keys)
        if args.destination == "slot" then
            return {
                succeeded = true,
                destination = "slot",
                uid = uid,
                slot = args.slot,
                recovered_keys = recovered.recovered_keys,
                confirmed_keys = trial_keys,
            }
        end
        local commit = chamelab.mifare.commit(args.card_name)
        local dictionary = chamelab.dictionaries.save({
            name = args.card_name .. " keys",
            keys = unique_keys(recovered.recovered_keys),
        })
        return {
            succeeded = true,
            uid = commit.uid,
            card_id = commit.card_id,
            slot = args.slot,
            recovered_keys = recovered.recovered_keys,
            confirmed_keys = commit.keys,
            dictionary_id = dictionary,
        }
    end,
}
