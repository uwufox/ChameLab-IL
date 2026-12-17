# Учебник: перенос ChameLab IL на новую версию

## Быстрый маршрут для будущего агента

Цель — перенести **все актуальные функции IL**, а не только визард, сохранив
новые возможности целевой версии. Этот раздел — порядок работы; подробные
файлы, исключения и проверки находятся ниже. Не считать старые версии, имена
веток и коммиты актуальными без проверки.

1. **Установить источники.** Зафиксировать путь и версию новой цели, её
   `git status --short --branch`, `git remote -v` и `git rev-parse HEAD`.
   Проверить реальный коммит оригинала, а не угадывать по имени `main`.
   Выяснить, есть ли более свежий, чем этот учебник, рабочий IL-исходник:
   патчи ниже — только снимки на 16 декабря 2026 года. Не перезаписывать
   пользовательские изменения и не включать их случайно в перенос.
2. **Подготовить эталон.** Если актуальный исходник IL недоступен, проверить
   SHA-256 полного патча из раздела 8 и восстановить его в отдельном чистом
   worktree от указанной для него базы. Ниже пример из исходного Git-клона;
   заменить пути на свои и выбрать ещё не существующий каталог. Это создаёт
   справочный эталон, а не меняет целевую версию:

   ```powershell
   $ref = 'D:\IL-port-reference'
   $patch = 'D:\ChameLab-IL\IL-fork-with-privacy-20261216-v2.patch'
   Get-FileHash -Algorithm SHA256 $patch
   git worktree add --detach $ref 0e15fef3f112660f5fb9081e4989ea62814aa1bf
   git -C $ref apply --check --index --binary $patch
   git -C $ref apply --index --binary $patch
   git -C $ref write-tree
   ```

   На каждом шаге проверять код завершения; не продолжать после ошибки.
   Контрольное дерево и хеш файла указаны в разделе 8. Сам учебник и патчи
   не входят в дерево этого снимка; сохранять их отдельно. Для баз `4411624`
   и `4dcc38a` есть отдельные патчи; выбирать патч по **точной базе**.
3. **Сопоставить, не подменять.** Сравнить новую цель с восстановленным
   эталоном по разделам 1–7 ниже и отметить, что уже есть в цели. Для двух
   отдельных каталогов сравнивать конкретные одноимённые файлы, например
   `git --no-pager diff --no-index -- <ЭТАЛОННЫЙ_ФАЙЛ> <ЦЕЛЕВОЙ_ФАЙЛ>`;
   код завершения `1` означает обнаруженные отличия. Новая версия —
   источник истины для своих возможностей, IL — для поведения форка.
   Не применять полный старый патч вслепую к новой версии.
4. **Перенести по зависимостям.** Сначала модели/сервисы, затем view-model,
   контролы и интерфейс, затем локализации и тесты. Группы: визард и его
   независимый Lua-плагин; оба вида слотов; маски ID/BLE и приватный режим;
   обновления и установка; релизы/CI; остальные изменения, только если они
   отсутствуют или требуют адаптации. Общие файлы править точечно, не
   заменять целиком. Сверить изменения с новой целью и с эталоном.
5. **Проверить поведение, а не только компиляцию.** Запустить адресные тесты
   и сборку из соответствующих разделов; сравнить ошибки с исходным
   состоянием цели. Проверить выбор не первого слота, переключение стилей,
   глобальный и отдельные UID, обновление масок, подсказки, независимость
   ID/BLE, а также настройки каналов обновления. Проверять Android-версию,
   подпись и оборудование только если они доступны и это требуется задачей;
   отсутствие реальной проверки явно указать.
6. **Завершить перенос.** Проверить `git diff --check`, итоговый список
   изменений, отсутствие секретов и случайных файлов. Обновить этот учебник,
   если пути или правила изменились, и при необходимости создать новый
   бинарный патч, указав точную базу, SHA-256 и результат контрольного
   применения. Не заменять старый снимок без необходимости. Указать, что
   проверено и что осталось непроверенным.

## Reference: IL port from 1.15.79 to 1.15.82

Historical pre-update backup: `D:\ChameLab-IL-backup-20261216-032514`.
It contains the pre-1.15.82 wizard and slot-view files, including untracked
plugin files. Treat it as a reference, not as the source of newer target files.
The old shared `ControlStyles.axaml` was **not** included in that backup; when
needed, inspect its pre-update Git version, for example:

```powershell
git show c6d0e50:software/chamelab/ChameLab/Styles/ControlStyles.axaml
```

The historical `IL-working-tree.patch` is UTF-16LE due to PowerShell
redirection; do not assume `git apply` can consume it directly. Verify its
encoding and contents before relying on it for recovery.

This guide is explicitly tracked despite the repository's `.gitignore` rule.
It is not included in the historical patch snapshots; preserve it separately
when transferring from a snapshot rather than from the branch.
Those snapshots also predate the two-toggle privacy settings and the slot-save
retry fix; use the current source for those changes.

## Learnings

- Compare the actual fetched target and final files; merge ancestry alone does
  not prove the fork retained all upstream behavior.
- Keep both the connected-device-only native wizard and the independently
  implemented Lua plugin, plus both selectable slot layouts.
- Inspect the APK's version code and signer; a successful incremental publish
  can leave a stale package that Android refuses to upgrade.
- Distinguish the eight pre-existing ClassicEnrollment translation-coverage
  failures from regressions in newly added resources.

Core wizard files:
- `software/chamelab/ChameLab.Core/Models/ClassicEnrollment.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.ClassicEnrollment.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.Plugins.cs`
- `software/chamelab/ChameLab/ViewModels/MifareWriteViewModel.cs`,
  `MifareKeyRecoveryViewModel.cs`, `CardsViewModel.cs`
- `software/chamelab/ChameLab/Controls/MifareWritePanel.axaml`
- `software/chamelab/ChameLab/Views/ToolsView.axaml`
- `software/chamelab/ChameLab.Tests/ClassicEnrollmentTests.cs`
- `software/chamelab/ChameLab.Core/Localization/Strings.resx`
- `software/chamelab/ChameLab.Core/Localization/Strings.ru.resx`
- `software/chamelab/ChameLab.Plugins/Examples/classic-key-enrollment/`

Slot-management appearance/reference files:
- `software/chamelab/ChameLab/Views/SlotsView.axaml`
- `software/chamelab/ChameLab/Views/SlotsView.axaml.cs`
- `software/chamelab/ChameLab/ViewModels/SlotsViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/SlotSideViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/SlotItemViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/SlotCardSectionViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/SlotEditorViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/LfSlotListViewModel.cs`
- `software/chamelab/ChameLab/Controls/SlotPicker.axaml`
- `software/chamelab/ChameLab/Controls/SlotPicker.axaml.cs`
- `software/chamelab/ChameLab/Controls/SlotBadge.axaml`
- `software/chamelab/ChameLab/Controls/SlotBadge.axaml.cs`
- `software/chamelab/ChameLab/Styles/ControlStyles.axaml` (shared list/card styles)

Slot-style preference added after the 1.15.82 port:
- `software/chamelab/ChameLab/Services/AppearanceService.cs`
- `software/chamelab/ChameLab/ViewModels/SettingsViewModel.cs`
- `software/chamelab/ChameLab/Views/SettingsView.axaml`
- `software/chamelab/ChameLab.Tests/SlotStyleTests.cs`
- New `Settings_SlotStyle*` resources in `Strings.resx` and each translated
  `Strings.*.resx`.

The native C# wizard and the `classic-key-enrollment` Lua example are distinct
implementations. Preserve both when the reference contains both; restoring the
plugin alone does not restore the native Tools wizard.

Port these together: slot option styles in `ToolsView.axaml`, slot command/index state in `ToolsViewModel.ClassicEnrollment.cs`, and the complete wizard stack. Keep dictionary menu counts on `DictionarySummary.KeyCount`. Preserve the target `SlotsView` and `ToolsView` layout, but insert the ClassicEnrollment section into the target's existing results scroll.

You are working on Windows. Port the complete **Classic key enrollment** wizard from a known-good, already patched ChameLab reference folder into a newer target version. Their structure should be close to ChameLab 1.15.79.

## Folders

- Known-good patched reference: `<REFERENCE_FOLDER>`
- Newer version to patch: `<TARGET_FOLDER>`

Treat the reference as the source of wizard behavior, visuals, and regression coverage. Treat the target as the source of truth for all other code and features. Do not replace whole target files with reference copies just to add the wizard.

## Required workflow

1. Inspect both folders before editing. Find the wizard implementation, all call sites, view markup/styles, shared models, tests, and existing scroll layout in the reference. Compare corresponding target files and note target-only changes that must be preserved.
2. Record `git status --short --branch`, staged and unstaged diffs, untracked and relevant ignored files, remote URLs, branch tips, and the original HEAD. Make a timestamped backup **outside** the target root before editing. Include binary files, deleted-file state, the guide, the Lua plugin, slot views, shared styles, and related view models. Verify the backup actually contains them.
3. If using a stash, remember that ordinary stashes omit untracked files unless explicitly included, and `-u` still omits ignored files. Do not drop a stash until **all** staged, unstaged, untracked, and deleted states have been restored and verified. Do not silently restore files the user had deleted. When saving a binary patch in PowerShell, use Git's `--output=<path>` rather than `>`/`Out-File`, which can change encoding.
4. Verify the actual target branch and its fetched commit. Local `main`, `origin/main`, and `upstream/main` can point to different commits. Here `origin` is the IL fork and `upstream` is the original repository; inspect `git remote -v` and fetch the intended remote before comparing. In the 1.15.82 port, local `main` and the then-local `upstream/main` were older than `origin/main`.
5. Compare the intended target with the working branch and merge or port deliberately; resolve conflicts by preserving the target's newer features as well as requested IL behavior. Merge ancestry alone proves history was included, **not** that later changes or conflict resolutions preserved every upstream feature. Inspect the final file diff against the chosen target, including changed workflows, version settings, and device identity; do not claim identical functionality solely from `merge-base --is-ancestor`.
6. Port the wizard in focused changes. Preserve target-version functionality, UI structure, localization, and project conventions. Copy missing wizard-only files when appropriate; merge shared files surgically. Never overwrite the merged target `ToolsView.axaml` or resource files with whole old copies.
7. Build after each coherent edit batch. Fix compile or binding errors before continuing. Run focused wizard and slot-style tests and inspect the final diff against the chosen target; distinguish intentional IL-only changes from accidental lost upstream changes.
8. If asked to produce and launch a Windows build, publish it, start the exact output executable, and verify that the process remains alive and its window responds.

## Port checklist

- Core enrollment model and combination/key logic.
- `ToolsViewModel.ClassicEnrollment.cs` (or its renamed equivalent): setup, slot selection, nonce capture/recovery, combination emulation, result handling, save/write actions, cancellation, and disconnect behavior.
- `ToolsViewModel.cs`: initialization, open command, tool enum/state/visibility/title, activation and device-state hooks.
- Tool tile registration and icon in `ToolsViewModel.Plugins.cs` (or its target equivalent).
- Gate the native wizard tile on a **connected** device and rebuild tiles on connection changes. Visibility across UI cultures is a separate requirement: retain both the all-cultures and disconnected-device tests. Preserve disconnect, cancellation, and reconnect handling; do not infer it from compilation.
- `ToolsView.axaml`: all wizard steps, slot cards, card picker, write panel, and any wizard-specific styles.
- Tests covering core combination logic and end-to-end view-model behavior.
- Required localization resources only where the reference uses them; keep target localization patterns intact.

## Known failure modes — check these explicitly

- **Slot cards can look wrong or appear unselectable if their styles are omitted.** The `.slotoption` styles may be near the top of `ToolsView.axaml`, outside the wizard markup block. Transfer/check the base, selected, pointer-over, and pressed styles as well as the wizard section. Do not assume copying the wizard markup copied those styles.
- **Prove slot selection works, not just that the page compiles.** Check the button command binding, the slot index passed by its command, `ClassicEnrollmentSelectedSlot`, and the selected-state notifications. Add or retain a focused test that selects a non-default slot and verifies both the selected index and selected tile state.
- **Dictionary menu counts must use summary data.** Key-target rows are built from `DictionarySummary`; their `DictionaryItemViewModel` does not have a loaded dictionary payload. Bind the displayed count to `Item.DictionarySummary.KeyCount`, never `Item.Dictionary.Count` (the latter accesses an unloaded payload and can render as zero). Search and fix every affected key-target menu, including `EmulatorCapturePanel.axaml`, `ToolsView.axaml`, `CardsView.axaml`, and `CardWritePanel.axaml` when present.
- **Do not transplant the entire `ToolsView.axaml`.** The newer version may have different grid rows, result scroll viewers, sizing, or other tools. Insert the wizard into the target's existing layout and preserve its newer controls. Compare the relevant scroll structure with the reference; correct only the wizard's scroll behavior, and avoid accidental nested clipping or a lost vertical scrollbar.
- **Android wizard scrolling:** keep the tool back/title header fixed, but place the complete Classic Enrollment content inside the target's existing `ResultsScroll` / `FillStack`. Do not leave the wizard body in the header row, where it can consume the viewport and become unreachable on Android.
- **Android app version:** `ApplicationDisplayVersion` must follow the app `Version`, not a hard-coded `1.0`. For local builds, set the target release as the fallback `Version` and derive `ApplicationDisplayVersion` from it; CI may pass both as global MSBuild properties. Keep `ApplicationVersion` as the separate integer Android version code. Runtime About/update UI must read the app entry assembly's informational version, not `ChameLab.Core`'s version. Never use `firmware/VERSION` as the app version.
- **Android upgrades require a non-decreasing version code and the same signer.** `ApplicationVersion` is the integer version code, not the display version. In this port, `1.15.79` on the phone had code `11579`; an APK with display version `1.15.82` but code `1` failed with `INSTALL_FAILED_VERSION_DOWNGRADE`. Code `11582` installed successfully. Inspect the existing package and follow the project's current version-code policy rather than blindly reusing either number. A Release build can still be signed with a local debug key: inspect its signer and do not call it production-signed without evidence.
- **MSBuild can reuse a stale APK when only global version properties change.** A second `dotnet publish` with `-p:ApplicationVersion=11582` exited successfully but left the old code-`1` APK unchanged. Build with fresh, isolated intermediates/output when version properties change; if the isolated assets file is missing, restore dependencies there, then publish. Always inspect the exact output APK with `aapt dump badging` and `apksigner verify`, rather than trusting a successful command or an old filename. An existing output directory can also contain unrelated older APKs.
- **Both slot styles are fork features.** The new style is the default, with a two-column `UniformGrid` and responsive `compactcards` / `shownumbers` logic in `SlotsView.axaml.cs`. The old style uses the backed-up pre-update card markup and `VirtualizingTileGrid` with `MinItemWidth=280` and the old zero column spacing. Keep both in the same slot list so selection, drag/drop, and the editor continue to use the same view model; do not replace the target slot view wholesale.
- **Slot-style setting:** `AppearanceService` persists `slotListStyle` as `legacy` or `modern`; missing or unknown values select modern. `SettingsViewModel` exposes the choices, `SettingsView.axaml` places the selector immediately after Accent color, and `SlotsViewModel.OnActivatedAsync` notifies the view when returning to Slots. Preserve this across ports, including localized labels and `SlotStyleTests`. Test new -> old -> new, persistence across reload, non-default slot selection, and both narrow and wide layouts. A desktop Avalonia test window with simulated slots can check panel types and visibility, but does not prove connected-device behavior.
- **Translation coverage has a known baseline issue.** At the 1.15.82 port, English and Russian contained the ClassicEnrollment resources, while each of the other eight translated resource files lacked 41 existing wizard keys. `LocalizationTests.Translation_HasEveryString` therefore failed for those eight languages before the slot-style additions. New slot-style strings were added to all languages. Compare missing keys against the actual pre-edit baseline; report existing failures exactly, do not hide them or misattribute them to new labels.
- **Intermittent slot-page crashes:** inspect fire-and-forget timer/event callbacks and cancellation during editor/page switches. Expected cancellation should be handled only when its token is cancelled; unexpected background refresh exceptions must be recorded with `DiagnosticLog`, not allowed to escape an `async void` timer callback. Do not claim a crash root cause without a device stack trace/logcat; reproduce and capture it before broader changes.
- **Keep test expectations aligned with the actual feature.** If the wizard is intentionally available in every culture, its visibility test must assert it is visible; do not retain an obsolete “hidden” expectation from a partial/disabled implementation.
- **Avoid malformed AXAML from scripted text insertion.** Prefer structured patches. After any markup edit, inspect the exact changed lines for literal escape text such as `` `r`n ``, misplaced elements, duplicate sections, and broken XML nesting. Build immediately to catch Avalonia binding/XAML errors.
- **Separate regressions from flaky unrelated tests.** Run the focused tests first. If a broader suite fails in unrelated timing/state tests, report the exact failures; do not change unrelated code or weaken those tests to make the run green.

## Verification commands

From `<TARGET_FOLDER>\software\chamelab`:

```powershell
dotnet build ChameLab.Desktop\ChameLab.Desktop.csproj -c Debug --no-restore
dotnet test ChameLab.Tests\ChameLab.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~ClassicEnrollment"
dotnet test ChameLab.Tests\ChameLab.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~SlotStyleTests|FullyQualifiedName~Translation_KeepsPlaceholders|FullyQualifiedName~PluralStrings_HaveEveryForm|FullyQualifiedName~ClassicEnrollment"
```

For Android packaging, use the target app version and a valid integer version
code explicitly. Choose a **new, empty** build/output location outside the
repository when checking a changed version code. The isolated location will
need a dependency restore if its assets file does not exist:

```powershell
dotnet publish ChameLab.Android\ChameLab.Android.csproj -c Release -f net11.0-android -r android-arm64 --artifacts-path <NEW_BUILD_FOLDER> -p:Version=<APP_VERSION> -p:ApplicationDisplayVersion=<APP_VERSION> -p:ApplicationVersion=<ANDROID_VERSION_CODE> -o <NEW_APK_FOLDER>
<ANDROID_SDK>\build-tools\<VERSION>\aapt.exe dump badging <SIGNED_APK>
<ANDROID_SDK>\build-tools\<VERSION>\apksigner.bat verify --verbose <SIGNED_APK>
adb devices -l
adb -s <SERIAL> shell getprop ro.product.cpu.abilist
adb -s <SERIAL> shell dumpsys package io.github.m0n5ter.chamelab.il
```

For an explicitly requested installation, verify the connected device and ABI,
existing version code, application ID, and signing compatibility first. Use
`adb -s <SERIAL> install -r <SIGNED_APK>`; never uninstall to work around a
signing mismatch or use a downgrade flag without the user's explicit consent.
Verify installed `versionName`, `versionCode`, and preferably the installed
`base.apk` SHA-256 against the local APK, especially when both builds have the
same version code. A successful install is not proof the app launched or that
the wizard was tested with a connected Chameleon.

For intermittent Android crashes, reproduce on a connected device and capture `adb logcat` around the crash before changing unrelated card/slot flows. A build without a device/logcat does not verify runtime crash behavior.

For a self-contained Windows x64 release when requested:

```powershell
dotnet publish ChameLab.Desktop\ChameLab.Desktop.csproj -c Release -r win-x64 --self-contained true -o <TARGET_FOLDER>\publish-windows-x64
```

## Completion report

State the backup path, target remote and commit, changed wizard/slot areas, exact build/test results, and output executable/APK path if produced. Report pre-existing failing tests separately and identify any work not verified on real hardware. Do not claim a new build was installed based only on matching its version string. Never claim the app was launched unless its process and responsive window were checked.

## Полная шпаргалка переноса ChameLab IL

### Зафиксированная база сравнения

Снимок сделан 16 декабря 2026 года по локальным Git-ссылкам, без получения
свежих изменений с сервера:

| Ссылка | Коммит | Значение |
|---|---|---|
| `main`, `upstream/main` | `0e15fef3f112660f5fb9081e4989ea62814aa1bf` | локально доступная оригинальная база 1.15.79 |
| `origin/main` | `4e05cea2718300aeb78ccef970135d7af2e3be69` | основная ветка форка, уже содержащая часть изменений до 1.15.82 |
| `IL`, `origin/IL` | `4411624701cb783a21b52a8b57fd8bb646ee4262` | контрольный коммит переноса до приватного демо-режима |

Рабочий снимок с приватным демо-режимом за 16 декабря 2026 года имеет Git-дерево
`e8b552f2bb1f3d34d11102a606f368ebd0f990dd`. Это **дерево, не коммит**: оно
включает отслеживаемые изменения и три новые файла приватности, которые на
момент создания ещё не были закоммичены. Файлы патчей и шпаргалка в это дерево
не входят. Актуальные `HEAD` и `origin/IL` нужно проверять отдельно. Состав и
проверка обоих патчей — в разделе 8.

`git diff main IL` показывает 99 изменённых путей/пар переименований;
`git diff origin/main IL` — 72. Это **не** означает, что все 99 изменений
придётся переносить: в новой оригинальной версии некоторые уже могут
присутствовать, отличаться или быть исправлены другим способом. В частности,
Lua MIFARE API, PCF7931 и значительная часть исправлений стабильности уже
содержатся в указанном снимке `origin/main`. Сравнивать надо реальные деревья
целевой версии и IL, а не только названия коммитов.

Полный машинный список для выбранной базы:

```powershell
git --no-pager diff --name-status 0e15fef3f112660f5fb9081e4989ea62814aa1bf 4411624701cb783a21b52a8b57fd8bb646ee4262
git --no-pager diff --stat <TARGET_COMMIT> 4411624701cb783a21b52a8b57fd8bb646ee4262
```

Файлы ниже указаны относительно корня репозитория. При переносе копировать
только отсутствующие самостоятельные файлы; общие файлы и поведение новой
версии объединять по смыслу. Действия с ключами и картами проверять на
тестовых данных и оборудовании, а не считать сборку доказательством работы.

### 1. Встроенный визард и отдельный Lua-плагин

Обязательный состав и детали подключения перечислены выше в `Port checklist`.
Дополнительно сохранить английское имя `NFC KeyEnrollment IronLogic`, русское
`Хак ключей IronLogic`, подключение к экрану Tools, иконку, регистрацию,
условие подключённого устройства и текущее управление состоянием:

- `software/chamelab/ChameLab.Core/Models/ClassicEnrollment.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.ClassicEnrollment.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.cs`
- `software/chamelab/ChameLab/ViewModels/ToolsViewModel.Plugins.cs`
- `software/chamelab/ChameLab/Views/ToolsView.axaml`
- `software/chamelab/ChameLab.Core/Localization/Strings.resx`,
  `Strings.ru.resx`; сверить все `Strings.*.resx` с базой новой версии.
- `software/chamelab/ChameLab.Tests/ClassicEnrollmentTests.cs`,
  `KeyRecoveryPanelTests.cs`, `LocalizationTests.cs`, `MifareWorkflowTests.cs`.
- `software/chamelab/ChameLab.Plugins/Examples/classic-key-enrollment/`:
  `manifest.json`, `main.lua`, `icon.svg`, `README.md`; описание в
  `docs/lua-plugins.md`. Это независимая реализация, не замена C#-визарду.

**Кнопка записи после автопоиска ключей.** Если все ключи целевой метки
найдены, а запись всё равно недоступна, проверить реактивное обновление
`CanExecute`, а не ослаблять проверку ключей. Раньше `WriteNowCommand` и
`WriteAnotherCommand` вызывали `_isHostBusy()` внутри селектора, но не
наблюдали за изменением занятости: после завершения автопоиска кнопка могла
остаться выключенной. В `MifareWriteViewModel` `IsHostBusy` отражает состояние
хоста, обе команды наблюдают его через `WhenAnyValue`, а
`RaiseHostStateChanged()` уведомляет об изменении. `ToolsViewModel.ClassicEnrollment`
вызывает это уведомление при изменении `IsBusy`; общий компонент также
используется экраном карт, поэтому проверить и `CardsViewModel`.
Сохранить остальные условия команд: для Gen2 по-прежнему нужны оба ключа
каждого сектора; во время поиска или другой операции запись запрещена.

Перенести регрессионные проверки в `KeyRecoveryPanelTests` и
`ClassicEnrollmentTests`: готовые ключи при занятом хосте, активация после
освобождения, повторная блокировка и доступность записи следующей метки.
Проверить реальную запись на тестовую метку при наличии оборудования.
Пользователь подтвердил исправление в Windows. Исторические patch-снимки от
2026-12-16 этого исправления не содержат; брать его из актуального исходника.

```powershell
dotnet test software\chamelab\ChameLab.Tests\ChameLab.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~KeyRecoveryPanelTests|FullyQualifiedName~ClassicEnrollment"
```

**Имена по умолчанию.** При подготовке и записи в слот использовать
`IL <UID>` с полным UID в верхнем регистре без пробелов внутри UID, например
`IL 6ABD5242`. Брать фактический UID новой или выбранной сохранённой карты,
заново рассчитывать имя при повторной подготовке и использовать его при пустом
поле имени слота. Пользовательское имя слота сохранять. Новый словарь ключей
по умолчанию называется `IL Enrolled Keys`, но его имя также можно изменить.
Проверять оба размера UID, существующую карту и собственные имена пользователя;
исторические patch-снимки от 2026-12-16 этих изменений не содержат.

Проверить сбор и восстановление nonce, подбор комбинаций, выбор не первого
слота, запись/сохранение и отмену, уход устройства и повторное подключение.
При ошибке сохранения слота результат и ключи остаются доступны; сообщение
показывает ошибку и предлагает повтор. Перед повторной записью проверяется
UID, ATQA и SAK карты в исходном слоте. Снимки патчей от 2026-12-16 v2
созданы до этого исправления и не содержат его.
После разрыва незавершённая команда должна завершаться ошибкой даже при
зависшей записи транспорта; проверьте `ChameleonConnection` и
`UsbCdcTransportTests`. Кнопка возврата с результата доступна и без устройства,
а запись в слот снова доступна после подключения.
`MainViewModel` включает общий поиск через существующий `ConnectViewModel` на всех
экранах: автоматически переподключается только последний USB/BLE endpoint, если
для него на экране подключения включено автоподключение. Прерванные операции,
в том числе запись в слот, автоматически не повторяются. При неожиданном обрыве
`DeviceService.ConnectionLost` включает немодальное сообщение; ручное отключение
не считается обрывом. Ошибки подключения повторяются с паузой, ручное отключение
остаётся уважено; во время обновления прошивки и других активных операций поиск
приостанавливается. При прекращении поиска незавершённая попытка отменяется.
При изменении COM-порта или идентификатора BLE требуется ручное подключение.
BLE поддерживается существующими мобильными и браузерными транспортами;
desktop-сборка регистрирует только последовательный транспорт.
Перенести и проверить `AutoConnectTests` и UI-проверку переподключения.
Тексты визарда в других языках могут использовать fallback; старые пропуски
локализаций нужно отдельно сопоставить с новой базой, а не скрывать тестами.

### 2. Слоты, стили и счётчики словарей

- `software/chamelab/ChameLab/Views/SlotsView.axaml`, `SlotsView.axaml.cs`;
  `ViewModels/SlotsViewModel.cs`, `SlotEditorViewModel.cs`;
  `Styles/ControlStyles.axaml`.
- `software/chamelab/ChameLab/Services/AppearanceService.cs`;
  `ViewModels/SettingsViewModel.cs`; `Views/SettingsView.axaml`;
  ресурсы `Settings_SlotStyle*` во всех `Strings*.resx`;
  `ChameLab.Tests/SlotStyleTests.cs`.
- Современный двухколоночный и старый варианты используют общие данные и
  операции слотов; настройка сохраняется, современный вариант — по
  умолчанию. В контрольном снимке переключатель **скрыт на Windows**.
  Проверить оба варианта, узкое/широкое окно, активный слот, выбор, редактор
  и drag-and-drop.
- Счётчики словарей: `Controls/CardWritePanel.axaml`,
  `Controls/EmulatorCapturePanel.axaml`, `Views/CardsView.axaml`,
  `Views/ToolsView.axaml` — данные из `DictionarySummary.KeyCount`.

### 3. Маскирование идентификаторов

- `software/chamelab/ChameLab/ViewModels/ChameleonViewModel.cs` и
  `Views/ChameleonView.axaml`: ID чипа и BLE-адрес скрыты по умолчанию,
  каждый переключается отдельно; после отключения или смены устройства
  снова скрыты. Сохранить доступность кнопок и подсказки.
- `software/chamelab/ChameLab.Core/Localization/Strings*.resx` — текст
  подсказки; `software/chamelab/ChameLab.Tests/DeviceBackupTests.cs` и
  `LocalizationTests.cs` — соответствующие проверки.
- Это только маска интерфейса: настоящий ID остаётся внутри приложения и
  в экспортируемом backup. Она не отключает удалённый доступ и не является
  защитой резервной копии или сетевого трафика.
- После контрольного коммита добавлен отдельный приватный демо-режим. Сохранять
  все его части вместе:
  - `ChameLab/Services/PrivacySettings.cs`: две сохраняемые настройки
    `privacyHideSensitiveData` (UID, дампы, ключи) и `privacyHideNames`
    (названия слотов, карт, папок и словарей). По умолчанию выключены;
    изменения немедленно уведомляют все прежние привязки. Если новое значение
    ещё не задано, любая включённая старая настройка соответствующей группы
    включает всю группу. После ручного изменения новое значение имеет приоритет
    над старыми, в том числе после перезапуска.
  - `ChameLab/ViewModels/ViewModelBase.cs` предоставляет `Privacy` всем
    использующим режим моделям. В `Views/SettingsView.axaml` после диагностики
    находится блок с двумя переключателями. `HideSlotUidsEffective`,
    `HideCardUidsEffective` и `HideDumps` отражают первую настройку, а
    настройки имён — вторую. `PrivacyNameInputConverter` также скрывает поле
    имени с UID при отключённом скрытии имён.
  - `ChameLab/Controls/PrivacyTextBlock.cs`: маска отображения
    `PrivacyTextBlock`, конвертеры `PrivacyMaskConverter` и
    `SlotCardPrivacyConverter`, `SlotLfNamesPrivacyConverter` и
    `SlotSummaryPrivacyConverter`. Для подсказок нужен `MultiBinding` с
    `PrivacyMaskConverter`: вложенный контрол в `ToolTip.Tip` в headless UI
    не наследовал `DataContext`. Конвертер не возвращает исходный текст, пока
    значения настроек не готовы. В строках карт слота учитываются тип данных
    и совпадение с сохранённой картой; `UidOnly` не скрывает тип карты.
  - `Views/SlotsView.axaml`: оба вида плиток и их подсказки, заголовок
    выбранного слота, HF/LF-карточки и их UID; `Views/ChameleonView.axaml`:
    активный HF/LF-слот и подсказки кнопок слотов. `Views/CardsView.axaml`:
    плитки сохранённых карт, редактор и дамп; `Views/DictionariesView.axaml`:
    списки и редактор словарей; `Views/ToolsView.axaml`: Classic Enrollment,
    HF-кадры, LF Lab, консоль и данные плагинов;
    `Views/MainView.axaml`: папки в навигации. Общие выборщики `CardPicker`,
    `SlotPicker`, `FolderPicker`, `DictionarySelector` и панели записи и
    сбора ключей также содержат маски. `Controls/PrivacyShield.cs` скрывает редактируемый
    контент до нажатия. Раскрытие действует только на этот элемент;
    `RevealScope`/`RevealScope2` задают смену карты, дампа или выбранного
    блока и повторно включают маску, как и закрытие панели или смена контекста.
    У редактора карты обновление содержимого использует `ContentRevision`,
    у Gen4 новые чтения и выбранные данные обновляют свои revision-свойства.
    Не привязывать scope к редактируемому тексту: маска закроется при вводе.
    Учитывать `ViewModels/CardEditorViewModel.cs`, `CardsViewModel.cs` и
    `ToolsViewModel.Gen4.cs`; при закрытии панели подписки на видимость
    предков снимаются. Повторно маскировать и при замене данных внутри той
    же формы, а не только при смене `DataContext`.
  - Дополнительно перенести маски сравнения дампов, инструментов T55xx, Gen4,
    PCF7931, QR-кода, mfkey32, конфликтов backup, действий с папками и
    уведомлений. Для сравнения `CompareFieldRow.IsUid` отличает UID от
    остальных полей. Конвертеры `BackupPathPrivacyConverter` и
    `EmbeddedPrivacyConverter` маскируют компоненты, сохраняя текст вопросов.
    Уведомления форматируются с `PrivateCardName`, `PrivateDictionaryName`,
    `PrivateFolderName`, `PrivateCardUid` или `PrivateFileName`.
  - `ChameLab.Core/Localization/Strings*.resx`: все ресурсы `Privacy_*`;
    `ChameLab.Tests/PrivacyTests.cs`; записи в обоих `CHANGELOG`.
- Маска меняет отображение, а не модель, команды, поиск или сохранённые
  данные. Известный UID может передаваться отдельно через `KnownUid`, но
  поиск других UID внутри произвольной строки использует эвристику для hex:
  возможны пропуски нестандартных форматов и маскирование похожих значений.
  Проверять вывод с тестовыми данными перед демонстрацией.
- Охват намеренно ограничен указанными элементами: другие экраны могут
  показывать реальные данные. При изменении настроек текущие уведомления
  закрываются; уже показанные ошибки и уведомления, отложенные до изменения
  настроек, могут остаться открытыми. При раскрытии QR
  он содержит настоящие данные карты. Это не защита экспорта или
  сети. ID чипа и BLE маскируются независимо и остаются скрыты по умолчанию.
  Предупреждение в настройках должно соответствовать фактическому охвату.
- При переносе проверить отдельно: обе настройки и их сохранение; переход со
  старых независимых настроек без раскрытия данных; обновление без
  перезапуска; оба стиля слотов, заголовок и строки HF/LF, подсказки,
  совпадающие и несовпадающие карты, папки и словари; неизменность моделей и
  независимость ID/BLE. Раскрыть одно поле, проверить соседние; перейти к
  другой карте и обратно, заменить содержимое той же формы, повторно открыть
  QR, изменить пару сравнения и байт/блок PCF7931. Проверить, что ввод в
  раскрытое поле не возвращает маску после каждой буквы. В Windows пользователь
  подтвердил исправление. Desktop Release, UI-тест и 46 выбранных тестов
  Privacy/Pyramid/DumpDiff/ClassicEnrollment/Gen4 прошли. UI-тест работает в
  отдельном headless-процессе с `MemoryKeyValueStore` и не должен использовать
  пользовательскую базу; один тест инициализирует Avalonia Dispatcher один раз.
  Не запускать одновременно сборки в один каталог: возможна блокировка PDB.
  Для повторной проверки:

```powershell
dotnet test software\chamelab\ChameLab.UI.Tests\ChameLab.UI.Tests.csproj -c Release --no-restore
dotnet test software\chamelab\ChameLab.Tests\ChameLab.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~PrivacyTests|FullyQualifiedName~Pyramid|FullyQualifiedName~DumpDiffTests|FullyQualifiedName~ClassicEnrollmentTests|FullyQualifiedName~Gen4"
dotnet build software\chamelab\ChameLab.Desktop\ChameLab.Desktop.csproj -c Release --no-restore
```

Исторические файлы patch до снимка v2 не содержат последующих расширений
редакторов и дампов. Сравнить новую цель с актуальным исходником или v2.

### 4. Обновления, версии и установка

- `software/chamelab/ChameLab.Core/Services/ReleaseFeed.cs`,
  `AppUpdateService.cs`, `AppInstallerDownload.cs`;
  `ChameLab/ViewModels/AppUpdateViewModel.cs`, `SettingsViewModel.cs`;
  `ChameLab/Views/SettingsView.axaml`; связанные `Strings*.resx`.
- По умолчанию `Stable IL`, отдельно выбирается `Stable official`; настройка
  сохраняется. IL-канал выбирает наибольший стабильный `il-vX.Y.Z` из
  `uwufox/ChameLab-IL`, пропуская draft/prerelease; официальный канал
  использует официальный источник. Предупреждать, что официальное приложение
  m0n5ter не содержит некоторые IL-функции, включая хак ключей IronLogic:
  на Android приложения могут устанавливаться рядом благодаря разным ID,
  но на других платформах установка может заменить форк. В частности, Windows
  использует тот же AppId и каталог, что оригинал. Версию берут из entry assembly.
- В нижней панели настроек при `Stable IL` показывать только ссылку `IL форк`
  на `uwufox/ChameLab-IL`; при `Stable official` сохранять все ссылки автора
  для текущего языка и добавлять ссылку форка последней. Переключение канала
  должно обновлять панель сразу, без перезапуска. Сохранить переводы названия
  и иконку `Icon.ilFork`.
- Windows: `ChameLab.Desktop/DesktopSetup.cs`, `Program.cs`, `SetupWindow.cs`,
  `ChameLab/Services/DesktopInstallation.cs`. Сохранить выбор и проверку
  установщика, загрузку и запуск setup без браузера, а также приветствие IL.
  Проверять обе ситуации: приложение установлено и запущено вне установки.
- `software/chamelab/Directory.Build.props` — fallback `VersionPrefix`;
  версия приложения и версия прошивки независимы. В новой версии обновить
  значение осознанно, не оставлять `1.15.82` автоматически.
- Android: `software/chamelab/ChameLab.Android/ChameLab.Android.csproj`,
  `MainActivity.cs`, `Properties/AndroidManifest.xml`. Сохранить отдельный
  `ApplicationId` `io.github.m0n5ter.chamelab.il`, метку ChameLab IL,
  display version от приложения и корректный числовой version code. Изменение
  ID создаёт другое приложение и не переносит его данные автоматически.
- Тесты: `ChameLab.Tests/AppUpdateServiceTests.cs`,
  `AppInstallerDownloadTests.cs`, `LocalizationTests.cs`.
  Для Android дополнительно проверить реальный APK, version code и подпись,
  как описано в `Verification commands`.

### 5. Ручной релиз и GitHub Actions

- `.github/workflows/il-release.yml` — единственная точка ручного запуска
  `workflow_dispatch` для релиза из ветки `IL`: проверка `VersionPrefix`,
  commit/tag и существующего релиза; обязательные checks, firmware, client,
  GUI; проверка и переименование файлов, SHA-256, черновик и публикация.
  Теги имеют вид `il-vX.Y.Z`. Повторное использование чужого тега или
  опубликованного релиза намеренно отклоняется.
- `.github/workflows/build_client.yml`, `build_firmware.yml`, `build_gui.yml`,
  `dotnet-checks.yml` — вызываемые workflow, передача commit/version,
  сборочные артефакты и проверки. В частности, release APK требует
  настроенные секреты `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`,
  `ANDROID_KEY_ALIAS`; не копировать значения ключей в Git или шпаргалку.
  iOS IPA в этом процессе предназначен для последующей подписи владельцем.
- В контрольном снимке `.github/workflows/on_push.yml` и `on_pr.yml` удалены;
  автоматические сборки от push/PR отключены. Остальные ненужные сценарии
  находятся в `.github/workflow-archive/` с расширением `.disabled`:
  `announce_release.yml`, `changelog_reminder.yml`, `check_google_play.yml`,
  `deploy_site.yml`, `deploy_wiki_to_pages.yml`, `on_pr_comment.yml`,
  `pr_review_cycle.yml`, `publish_google_play.yml`; рядом `README.md`.
  Сверить новые workflow целевой версии, чтобы случайно не включить их.
- `CHANGELOG.md`, `CHANGELOG.ru.md`: сохранять историю новой версии и
  отдельно добавлять изменения IL. Для публикации текущего workflow нужен
  раздел `### Summary` именно для выпускаемой версии в английском changelog.
- Обновить `software/chamelab/README.md` и `docs/lua-plugins.md` под
  фактические возможности, но не перезаписывать документацию новой версии.
  Наличие workflow не доказывает, что удалённый релиз реально собрался:
  проверять конкретный запуск, задания и опубликованные файлы.

### 6. PCF7931 и Lua MIFARE API

Эти изменения есть в сравнении с оригинальным снимком `0e15fef`, но уже
есть в `origin/main` `4e05cea`: переносить только если целевая версия их
не содержит или содержит несовместимую реализацию.

- PCF7931: `software/chamelab/ChameLab.Core/Protocol/ChameleonClient.Pcf7931.cs`,
  `ChameLab/ViewModels/ToolsViewModel.Pcf7931.cs`, `Views/ToolsView.axaml`,
  `ChameLab.Core/Localization/Strings*.resx`, `ChameLab.Tests/Pcf7931Tests.cs`.
  Сохранить preset и опцию после записи с порядком записи `0x1F=02`,
  затем `0x1E=02`, а также подтверждения опасных операций.
- Lua: `ChameLab.Plugins/PluginHost.cs`, `PluginMifareApi.cs`,
  `PluginMifareApi.Read.cs`, `PluginMifareApi.AutoRead.cs`, `PluginUiApi.cs`;
  `ChameLab.Cli.Tests/PluginMifareTests.cs`, `docs/lua-plugins.md`.
  Сохранить `read_block`, `read_1k`, `auto_read`, их разрешения, проверку
  параметров, прогресс и восстановление режима устройства.
- Примеры: `ChameLab.Plugins/Examples/device-demo/README.md`, `main.lua`,
  `manifest.json`, `modules/read.lua`, `modules/read-examples.lua`,
  `modules/auto-read.lua`, а также синхронный бинарный `device-demo.zip`.
  После изменения исходников заново проверить соответствие ZIP и исходников.

### 7. Стабильность, тесты и локальные исключения

- Сопоставить async/cancellation/error handling с целевой версией:
  `ChameLab/ViewModels/CardsViewModel.cs`, `CardsViewModel.Qr.cs`,
  `DictionariesViewModel.cs`, `MainViewModel.cs`, `PageViewModelBase.cs`,
  `SettingsViewModel.cs`, `SlotEditorViewModel.cs`, `SlotsViewModel.cs`,
  `SyncViewModel.cs`, `ToolsViewModel.Compare.cs`, `ToolsViewModel.Hf.cs`,
  `AppUpdateViewModel.cs`. Сохранять более новые исправления цели, не
  подменять обработку ошибок молчаливым продолжением.
- Регрессии: `ChameLab.Tests/EmulatorCaptureTests.cs`,
  `LibrarySqliteTests.cs`, `BleTransportTests.cs`, `MifareWorkflowTests.cs`;
  другие тесты перечислены в соответствующих разделах. Проверить отмену
  polling, переходы экранов, закрытие формы во время поиска и ошибки БД.
- **Асинхронное восстановление ключей:** в
  `ChameLab.Tests/EmulatorCaptureTests.cs` появление ключа или завершение
  `RefreshAsync` не означает окончания фонового восстановления. В тесте
  `NewNonceQueuesLatestSnapshotWithoutCancellingOrHidingOtherKeys` перед
  изменением данных дождаться `!capture.IsRecovering`, а перед проверкой
  отложенного запроса — сигнала `SectorEngine.DelayedStarted`; общие очереди
  запросов и ожиданий должны быть потокобезопасными. Проверять, что после
  освобождения запроса обработан именно последний снимок нонсов, а ключ другой
  группы сохранился. В `SavingWithCollectionDisabledClearsUiOnlyAfterSuccessfulSave`
  также дождаться завершения восстановления перед отключением сбора.
  Эти исправления находятся в коммите `5c0573b` и не входят в старые снимки
  патчей из раздела 8. Не заменять синхронизацию фиксированными задержками.
  Проверка:

  ```powershell
  dotnet test software\chamelab\ChameLab.Tests\ChameLab.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~EmulatorCaptureTests"
  ```

- `.gitignore`: локальные сборки, пакеты, ключи подписи и личные настройки
  не должны случайно попадать в коммит. Эта шпаргалка добавлена явно, хотя
  правило исключения сохраняется. Папка
  `build-android-arm64` игнорируется; локальные файлы не удалять. Не добавлять
  в репозиторий удалённые ранее архивы плагинов только ради переноса.
- В сравнении деревьев с `main` нет изменений исходников `firmware/`.
  Сборочные workflow прошивки изменены; не путать это с патчем прошивки.

### 8. Полный patch: назначение и проверка

Актуальные снимки за 16 декабря 2026 года лежат рядом со шпаргалкой.
Они содержат изменения приватности редакторов, дампов и независимого
раскрытия полей, а также headless-тесты:

| Файл | Точная исходная база | Результат | SHA-256 |
|---|---|---|---|
| `IL-fork-with-privacy-20261216-v2.patch` | `0e15fef3f112660f5fb9081e4989ea62814aa1bf` | полный IL со всеми изменениями до этого снимка | `943B14072FA44AF488C5A47FE41B116EB46229E43EF7583309D08DDB8344944B` |
| `IL-privacy-after-4dcc38a.patch` | `4dcc38a4884c2e72c5e73d2174b39272b00a6bb9` | расширения после указанного коммита | `8406892AB192153ACB0160049B64CE12E9D6B7E9C6CD2C7EB502587D037F0679` |

Оба проверены `git apply --cached --check --binary` и применением в
изолированных индексах. Дерево полного патча:
`48af64e651c7d297341e3aff7862a598328a4c98`; дополнительного:
`40d6901062f986cc51bfa032db87ccf7d1aaaf74`. Код совпадает; различаются
только учебник и три исторических patch-файла, которые уже присутствуют в
базе `4dcc38a`, но отсутствуют в исходной базе полного патча. Оба снимка
исключают актуальный учебник и все patch-файлы: хранить их отдельно. Выбрать
**один** снимок по точной базе, а не применять их друг за другом.

Предыдущие исторические снимки:

| Файл | Точная исходная база | Результат | SHA-256 |
|---|---|---|---|
| `IL-fork-with-privacy-20261216.patch` | `0e15fef3f112660f5fb9081e4989ea62814aa1bf` | весь IL и демо-режим на дату снимка | `14BFBBBABDDFFC7B856EDECB2044BB7065F2C91A9BBBD89B2BCFF17C73A7E6EC` |
| `IL-privacy-after-4411624.patch` | `4411624701cb783a21b52a8b57fd8bb646ee4262` | только изменения после контрольного коммита | `36D8001736AC999C8100226BBDD0CD96F70087B07BB31C75FDE2F18C98122AA9` |

Оба патча проверены `git apply --cached --check --binary` и применением к
изолированному индексу соответствующей базы. Оба восстанавливают одно и то же
дерево `e8b552f2bb1f3d34d11102a606f368ebd0f990dd`. Для восстановления выбрать
**один**, соответствующий исходной базе; не применять оба последовательно.
Создание и проверка не изменяли рабочий Git index. Полный патч содержит
переименования, удаления и бинарные файлы; дополнительный включает 22 пути,
в том числе три новых файла приватности. Снимки не включают эту шпаргалку,
патчи, другие неотслеживаемые или игнорируемые файлы, пользовательские данные
и историю коммитов. Правило `*.patch -text` в `.gitattributes` сохраняет байты
патчей и их хеши при checkout на разных платформах. Хранить нужные файлы отдельно; при изменении исходников
создавать новые снимки и заново проверять контрольные суммы и результат.

Исторический снимок, сохранённый для сравнения:

Рядом с этой шпаргалкой лежит `IL-fork-4411624.patch`: полный бинарно
совместимый Git diff **от `0e15fef` до `4411624`**, включая переименования,
удаления и бинарный `device-demo.zip`. SHA-256:
`CA1B4744E1F315C14839DDD0736C2C84B44896548294E35D851FE0AE1032FF52`.
Проверка применением к временному Git index базового коммита дала в точности
дерево `209e4eaf3d587bbbca33be62e655d9c2242182bd` коммита IL.
Git может предупреждать о whitespace из-за сохранённых окончаний строк;
не исправлять окончания автоматически ценой изменения контрольного дерева.

Этот исторический patch не содержит приватный демо-режим. Он не включает этот
документ, неотслеживаемые/игнорируемые файлы, локальные сборки,
ключи, настройки пользователя и историю коммитов.

Для точного восстановления применять только в **отдельной чистой копии**
на указанном базовом коммите, после проверки статуса и наличия файлов:

```powershell
git status --short --branch
git rev-parse HEAD
Get-FileHash -Algorithm SHA256 <ПУТЬ_К_PATCH>
git apply --check --binary <ПУТЬ_К_PATCH>
git apply --binary <ПУТЬ_К_PATCH>
git diff --stat
```

Не применять этот полный patch вслепую к новой версии: он включает и
удаления workflow, и изменения, уже имеющиеся в более новой базе.
`git apply --check` не доказывает сохранение новой функциональности.
При конфликтах разбирать соответствующие изменения по разделам выше и
проверять фактический итоговый diff. Не применять `--reject`, `--3way`,
force или массовую замену файлов без понимания и проверки результата.
После переноса выполнить адресные тесты из разделов выше, сборку и отдельно
проверить GitHub Actions и аппаратные сценарии, если они доступны.
