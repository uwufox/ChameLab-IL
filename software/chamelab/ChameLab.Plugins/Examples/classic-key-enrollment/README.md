# Classic key enrollment plugin

This package ports the complete Classic key enrollment workflow to the standard Lua plugin system.
It uses native slot, card, text, confirmation, progress, nonce, and combination-trial dialogs in the GUI.
The batch action is for the terminal and unattended scripts.

## Package

From the repository root:

```text
chamelab -c "plugin pack --folder software/chamelab/ChameLab.Plugins/Examples/classic-key-enrollment --out classic-key-enrollment.zip"
```

In the GUI:

1. Open **Tools > Add tool > Import ZIP**.
2. Select `classic-key-enrollment.zip`.
3. Review the exact fingerprint and permissions.
4. Enable the tool.
5. Open **Classic key enrollment**, choose **Enrollment wizard**, and press **Run**.

The wizard:

1. **Setup:** uses a native dropdown slot selector and one UID source: random 4-byte generation, manual 4-byte UID, or a saved MIFARE Classic 1K card.
2. **Collect:** replaces the slot, starts key collection, and collects reader nonces until a recoverable pair exists or the deadline is reached.
3. **Trial:** recovers sector/key-type candidates with mfkey32, shows unique keys as `S00 A  112233445566`, and offers Manual or Automatic combination mode.
   - Manual mode applies combinations one by one with **Previous**, **Next**, and **Finish** choices.
   - Automatic mode uses the native field-driven combination panel.
4. **Final:** confirms the winning combination and asks for the destination:
   - **Write to slot** keeps the confirmed image in the selected HF emulator slot.
   - **Save to card library** reads back the image, saves a card, remembers the actual key positions in Known card keys, and creates a key dictionary.
   - **Write to a blank card** performs the library save and opens the shared card writing dialog for the saved result.
   - **Keep in slot and save to library** keeps the trial image active and also saves the read-back card.
   - **Keep in slot and write to blank card** keeps the trial image active and opens the shared card writing dialog.
   - **Save everywhere** keeps the slot image, saves the card and keys, and opens the shared card writing dialog.
9. Offers **Start over** or **Exit** after a successful final save. Because Lua plugin invocations own one MIFARE capture session, Start over finishes the current invocation; press **Run** again to begin at slot selection.

Automatic advancement waits for a clear RF field, reader tap entry/removal, and the 850 ms clear interval.
The last and single combination stays available for explicit success or cancellation.

## Permissions

- `device.read`: slot, firmware, capture, and RF field state.
- `device.write`: replace the chosen HF image and trial combinations.
- `recovery.mfkey32`: recover keys from captured reader authentications.
- `library.read`: select a saved MIFARE Classic source card and existing library data.
- `library.write`: save the winning card and an enrollment key dictionary.
- `known-keys.write`: merge confirmed key positions into Known card keys.

## Batch action

```text
chamelab -c "plugin run --id chamelab.classic-key-enrollment --action enroll_batch --args '{\"slot\":1,\"uid\":\"00112233\",\"capture_seconds\":30,\"trial_seconds\":900,\"card_name\":\"Classic enrollment\",\"destination\":\"library\"}'"
```

The batch action requires an explicit four-byte UID and does not display the field-driven combination picker.
It captures the full selected duration and applies the first recovered candidate at each sector/key-type position.
`destination` accepts `slot`, `library`, `blank`, `slot_library`, `slot_blank`, or `slot_library_blank`; blank-card destinations require the interactive wizard and cannot open a physical write dialog in terminal-only batch mode.

## Limits and device state

- Capture timeout: 5-120 seconds.
- Combination timeout: 1-1800 seconds.
- Maximum 256 combinations.
- Maximum 1024 distinct captured authentications.
- Card names: 1-100 characters.
- Only 4-byte UID is supported by the batch action; the interactive source can use a saved 4-byte or 7-byte Classic 1K UID, subject to the host prepare_1k API.

The selected HF image is replaced persistently. The LF card is left alone. The previous active slot and device mode, plus the generated card's pre-capture write/detection settings, are restored during cleanup.
An enrollment card and Known card keys can be saved before later cleanup failures; verify slot and card state after a lost connection or interrupted run.
