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

local function recover(uid, slot, capture_status)
    assert(capture_status.ready_groups > 0,
        "No recoverable pair was captured. Present the Chameleon to the reader at least twice during collection.")
    local keys = chamelab.ui.progress("Recover keys", "Calculating MIFARE Classic keys from reader authentications...",
        function(report)
            return chamelab.mifare.recover()
        end)
    assert(#keys > 0, "No keys matched the captured authentications.")
    return { uid = uid, slot = slot, nonces = capture_status.nonces, recovered_keys = keys }
end

local function trial_and_save(uid, slot, capture_status, trial_seconds, card_name)
    local recovered = recover(uid, slot, capture_status)
    local trial = chamelab.ui.trial_combinations(recovered.recovered_keys, {
        timeout_seconds = trial_seconds,
        title = "Trial key combinations",
        message = "Remove the Chameleon between reader taps. The host advances each candidate after a clear field event.",
    })
    if not trial.succeeded then
        return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
    end

    local destination = chamelab.ui.choose("Save the winning enrollment",
        "Choose where to keep the confirmed combination.",
        {
            { id = "slot", label = "Write to slot", description = "Leave the confirmed combination in the selected emulator slot." },
            { id = "library", label = "Save to card library", description = "Save the read-back image and remember the confirmed Known card keys." },
            { id = "blank", label = "Write to a blank card", description = "Save the result, then open the shared card writing dialog for a blank or writable tag." },
        },
        { presentation = "radio", default = "library" })
    if destination == nil then
        return { cancelled = true, uid = uid, slot = slot, recovered_keys = recovered.recovered_keys }
    end

    if destination == "slot" then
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

    if destination == "blank" then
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
        title = "Collect reader authentications",
        message = "Present the Chameleon to the reader repeatedly and remove it from the RF field between taps.",
    })
end

return {
    enroll = function(args)
        assert(chamelab.ui and chamelab.ui.available,
            "This action needs plugin dialogs. Use enroll_batch in a noninteractive host.")
        validate_seconds(args.capture_seconds, args.trial_seconds)

        local slot = chamelab.ui.select_slot({
            title = "Select enrollment slot",
            message = "Choose the HF slot to replace with a blank MIFARE Classic 1K image.",
            sense = "hf",
        })
        if slot == nil then return { cancelled = true } end

        local uid_choice = chamelab.ui.choose("Choose enrollment UID",
            "Use a random UID or copy the UID from a saved MIFARE Classic card.",
            {
                { id = "random", label = "Random 4-byte UID" },
                { id = "saved", label = "Saved MIFARE Classic card" },
            },
            { presentation = "radio", default = "random" })
        if uid_choice == nil then return { cancelled = true } end

        local uid = random_uid()
        local default_name = "Classic enrollment " .. uid
        if uid_choice == "saved" then
            local card = chamelab.ui.select_card({
                title = "Choose source card",
                message = "Only the UID is copied into the generated enrollment image.",
                tag = "Mifare1024",
            })
            if card == nil then return { cancelled = true } end
            uid = card.uid
            default_name = "Classic enrollment " .. card.name
        end

        local card_name = chamelab.ui.input("Name the result", "Saved card name", default_name)
        if card_name == nil then return { cancelled = true } end
        card_name = string.gsub(card_name, "^%s+", "")
        card_name = string.gsub(card_name, "%s+$", "")
        assert(card_name ~= "" and #card_name <= 100, "Card names must contain 1-100 characters.")

        if not chamelab.ui.confirm("Replace HF card?",
            "Replace HF slot " .. slot .. " with UID " .. uid
                .. "? The selected LF card is kept; the generated image remains in the slot after capture.") then
            return { cancelled = true }
        end

        prepare(uid, slot)
        local capture_status = collect(args.capture_seconds)
        return trial_and_save(uid, slot, capture_status, args.trial_seconds, card_name)
    end,

    enroll_batch = function(args)
        assert(args.slot >= 1 and args.slot <= 8, "Choose a slot from 1 to 8.")
        validate_seconds(args.capture_seconds, args.trial_seconds)
        assert(args.card_name ~= nil and args.card_name ~= "" and #args.card_name <= 100,
            "Card names must contain 1-100 characters.")
        assert(args.destination == "slot" or args.destination == "library" or args.destination == "blank",
            "Choose destination: slot, library, or blank.")
        if args.destination == "blank" then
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
            if destination == "blank" then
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
