# Security and bug remediation tracker

Statuses mean: `Open` = not yet verified; `CodeVerified` = owning code change and automated checks passed; `HardwarePending` = code checks passed but required Windows/driver/device evidence remains; `Blocked` = a documented dependency prevents the check; `Closed` = all required evidence is recorded. An audit row with a conditional risk is not considered a confirmed exploit merely because it is tracked.

Current source baseline: `e8d9eb7`. Current remediation branch: `codex/security-remediation`. Expected task commits are listed individually; replace `pending` only after the named commit exists. Do not mark findings fixed ahead of their task evidence.

## Primary audit findings

| ID | Audit item | Planned task(s) | Required verification | Status | Commit |
|---|---|---:|---|---|---|
| F01 | Driver package publisher/version/hash verification | 05, 06 | Package allowlist, signature/hash and protected staging tests; Windows VM | CodeVerified | this commit; see git log |
| F02 | Temporary installer file replacement window | 05, 06 | Protected path and same-file identity tests; integrity-level VM | CodeVerified | this commit; see git log |
| F03 | Process-name shutdown and installer cleanup behavior | 02, 13, 15 | Exact process identity, timeout, recovery tests; uninstall VM | Open | pending |
| F04 | HidHide shared active state ownership | 03 | Ownership/recovery unit tests; shared-driver VM | HardwarePending | this commit; see git log |
| F05 | HidHide restoration failures and lost durable state | 03, 15 | Journal failure/restart/multi-session tests; VM ACL validation | HardwarePending | this commit; see git log |
| F06 | Unscoped parent-device hiding | 04 | Device ancestry/class/container filtering tests; hardware matrix | Blocked | this commit; see git log |
| F07 | Virtual output starts despite hide failure or false status | 04 | Fail-closed state tests; actual game/API validation | Blocked | this commit; see git log |
| F08 | Engine initialization and worker exception lifecycle | 02 | Fault-injection lifecycle tests | CodeVerified | this commit; see git log |
| F09 | Engine stop timeout and premature resource disposal | 02, 15 | Stop timeout/handle lifetime tests; maintenance integration | Open | pending |
| F10 | Enable before device selection does not reconcile output | 02 | Enable/select/reconnect state tests | CodeVerified | this commit; see git log |
| F11 | Raw joystick handle remains open after automatic-mode switch | 07 | Mode-switch handle ownership tests; physical controller | Blocked | this commit; see git log |
| F12 | Xbox 360 VID/PID filter hides physical controller | 07 | Virtual-device ancestry/identity tests; Xbox 360 hardware | Blocked | this commit; see git log |
| F13 | Hotplug can select stale or ambiguous device | 08 | Hotplug/identity/ambiguous-selection tests; USB/BT/Joy-Con | HardwarePending | this commit; see git log |
| F14 | Rumble remains active across disable/disconnect | 08 | Rumble epoch and zero-before-close tests; device validation | HardwarePending | this commit; see git log |
| F15 | Structurally invalid but parseable profile can crash startup | 10 | Null/limit/schema/migration validation tests | CodeVerified | this commit; see git log |
| F16 | Non-atomic settings persistence and lost exit flush | 12 | Atomic replace/failure/exit debounce tests | Blocked | this commit; see git log |
| F17 | Stale mapping capture can overwrite active profile | 09 | Capture generation/profile-switch race tests | CodeVerified | this commit; see git log |
| F18 | Invalid axis ranges and overlapping deadzones | 11 | Axis invariant boundary tests | CodeVerified | 11a follow-up boundary tests passed; see git log |
| F19 | Installer reports success before process completion | 06 | Cancellation/exit-code/reboot/concurrency tests; VM installer | Blocked | this commit; see git log |
| F20 | Startup registration uses wrong user and survives uninstall | 14, 15, 21 | SID/ACL/status/uninstall tests; standard/elevated/alternate-user VM | Open | pending |
| F21 | Manual workflow version input reaches PowerShell syntax | 16 | Malformed input/AST and workflow permission checks | Open | pending |
| F22 | Curve editor clamp can throw for close points | 11 | Minimum spacing and endpoint drag tests | CodeVerified | 11a follow-up full suite passed; see git log |
| F23 | Update failures can be shown as up-to-date | 17 | Typed network/metadata/SemVer outcome tests | Open | pending |
| F24 | Curve marker differs from processed controller output | 18 | Preview/output coordinate equivalence tests; UI check | Open | pending |
| F25 | Curve rendering rebuilds LUT and duplicate handlers fire | 19 | Cache invalidation/notification tests and allocation/frame measurement | Open | pending |

## Supplemental risks and evidence gaps

| ID | Risk/evidence gap | Planned task(s) | Required verification | Status | Commit |
|---|---|---:|---|---|---|
| G01 | ViGEm lifecycle, native updater, provenance and compatibility | 05, 22, 23 | Exact shipped version, official provenance, signatures/hashes, lifecycle/advisory review | Open | pending |
| G02 | README makes an overbroad XInput claim | 04, 22, 23 | Claim tied to supported APIs and observed per-device behavior | Blocked | this commit; see git log |
| G03 | Framework-dependent install may lack required runtime | 16, 23 | Runtime-absent clean VM detects prerequisite and follows documented flow | Open | pending |
| G04 | App, installer and uninstaller are unsigned | 22, 23 | Signer, timestamp, chain and artifact hash verification; otherwise release remains unsigned/blocked | Open | pending |
| G05 | Fixed IPC names and ACL/peer identity are unverified | 03, 13, 15, 21 | Identity, ACL, process peer and cross-integrity VM tests | Open | pending |
| G06 | Update ShellExecute URL is not constrained | 17 | Scheme/host/repository allowlist and rejection tests | Open | pending |
| G07 | Broad elevated UI/native/network boundary | 21 | Real privilege operation matrix; minimum privilege or documented evidence-based architecture decision | Open | pending |
| G08 | Non-finite input and generic rest-zero trigger calibration | 10, 11, 20, 23 | Finite neutral behavior, explicit calibration modes, representative raw-device tests | HardwarePending | Code tests passed; representative physical-controller checks remain for Task 23 |
| G09 | Seqlock ordering lacks memory-model proof | 20, 23 | Barrier rationale, correlated-field stress, allocation and latency results | Open | pending |
| G10 | Hardware, visual, DPI and sustained performance evidence missing | 23 | Windows install/device/UI/performance matrix with explicit NotTested entries | Open | pending |
| G11 | Independent audit reviewer was unavailable | 24 | Reviewer result if available, otherwise disclose tool limitation and self-review scope | Open | pending |

## Task commit ledger

| Task | Commit message | Actual commit | Validation / remaining evidence |
|---:|---|---|---|
| 01 | `docs: establish remediation baseline and issue traceability` | this commit; see git log | Baseline commands and tracker scope recorded in this commit. |
| 02 | `fix: make engine lifecycle and shutdown state reliable` | this commit; see git log | Release build 0 warnings/0 errors; engine tests 6/6; full suite 37/37. Physical drivers and device shutdown remain for later validation. |
| 03 | `fix: preserve HidHide ownership and durable recovery state` | this commit; see git log | Release build 0 warnings/0 errors; HidHide ownership tests 8/8; full suite 45/45. Elevated ProgramData ACL and cross-user/session VM validation remain pending. |
| 04 | `fix: restrict hide targets and gate unhidden virtual output` | this commit; see git log | Release build 0 warnings/0 errors. xUnit discovery ran, but execution was blocked: Core.Tests.dll and dependent AxisTune.Output.dll failed Windows Code Integrity Enterprise signing-level checks (events 3033/3077, policy {0283ac0f-fff1-49ae-ada1-8a933130cad6}); App.Tests reported 27 failures / 0 passes because its test methods could not load AxisTune.Output.dll. No feature tests are considered passed. Exact HID-only targets, fail-closed output, and pending recovery state are implemented; game/API and controller validation remains for Task 23. |
| 05 | `fix: authenticate and protect staged driver packages` | this commit; see git log | Release build 0 warnings/0 errors; focused DriverPackageSecurityTests 3/3. Removed the dynamic latest-release download and installer launch path; both buttons open fixed vendor release URLs. No unverified package is staged, so the replacement window is eliminated. Actual pinned package provenance remains unresolved and in-app installation stays disabled. |
| 06 | `fix: expose verified driver releases without installer execution` | this commit; see git log | Release build 0 warnings/0 errors. DriverInstallationTests added but the runner again could not load unsigned AxisTune.App.Tests.dll under the local Code Integrity policy (0x800711C7); no tests are claimed as passed. UI now exposes one official release-page action per driver and no install subprocess or false completion state. |
| 07 | `fix: enforce one input mode and identify virtual devices safely` | this commit; see git log | Release build 0 warnings/0 errors. VirtualDeviceIdentityTests added; focused attempt failed to load AxisTune.Output.dll under Code Integrity (0x800711C7), so tests are not claimed as passed. Device-path/parent hardware-ID identity work is enumeration-only; physical Xbox 360 and hot-plug matrix remain for Task 23. |
| 08 | `fix: reconcile hotplug selection and stop stale rumble` | this commit; see git log | Release build 0 warnings/0 errors; focused device lifecycle and rumble tests 8/8. USB/BT/Joy-Con and physical rumble evidence remains for Task 23. |
| 09 | `fix: scope binding capture to the active mapping session` | this commit; see git log | Release build 0 warnings/0 errors; App.Tests 48/48; Core.Tests 31/31. Capture replacement, stale cancel and profile/mapping generation cases are covered. UI/hardware interaction remains for Task 23. |
| 10 | `fix: validate profile documents before runtime loading` | this commit; see git log | Release build 0 warnings/0 errors; App.Tests 58/58; Core.Tests 31/31. Covers null structures, bad enums/limits, corrupt-file backup, versionless migration, future-schema write protection and settings bounds. Multi-monitor/DPI behavior remains for Task 23. |
| 11 | `fix: enforce axis invariants and calibrate raw mappings` | this commit; see git log | Initial focused test execution was blocked by Windows Code Integrity (0x800711C7); follow-up `11a` later exposed and corrected one float-boundary defect and an over-specific exception assertion, then verified all 128 tests. Physical controller calibration remains pending. |
| 11a | `fix: honor minimum axis span at float boundaries` | pending | Focused axis/curve tests 15/15; full solution tests 128/128. Generic trigger hardware calibration remains pending. |
| 12 | `fix: persist settings atomically and flush pending edits` | this commit; see git log | Release build 0 warnings/0 errors. PersistenceTests were added and attempted, but AxisTune.App.Tests.dll was blocked by Windows Code Integrity (0x800711C7); no persistence tests are claimed as executed. Atomic writes use a same-directory flushed temp, cross-process path mutex, baseline-hash conflict detection, one preserved pre-replacement backup, latest-snapshot coalescing, and exit flush. Runtime filesystem and multi-process validation remains blocked. |
| 09 | `fix: scope binding capture to the active mapping session` | pending | Capture generation tests. |
| 10 | `fix: validate profile documents before runtime loading` | pending | Schema, limits, corruption and migration tests. |
| 11 | `fix: enforce axis invariants and calibrate raw mappings` | pending | Axis, curve and raw calibration boundary tests. |
| 12 | `fix: persist settings atomically and flush pending edits` | pending | Save/replace/exit persistence tests. |
| 13 | `fix: authenticate instance identity and local control messages` | pending | Process identity and IPC authorization tests; Windows ACL tests as applicable. |
| 14 | `fix: bind startup registration to verified user and installation` | pending | Per-user registration tests and Windows account validation. |
| 15 | `fix: scope installer shutdown and recover owned driver state` | pending | Maintenance helper tests and uninstall VM. |
| 16 | `fix: validate manual build inputs and installer prerequisites` | pending | Workflow input checks, app/helper publish and Inno build. |
| 17 | `fix: report update failures and restrict release links` | pending | Update outcome, SemVer and URL tests. |
| 18 | `fix: align curve preview with processed controller output` | pending | Coordinate equivalence tests and visual confirmation. |
| 19 | `perf: cache curve rendering and deduplicate edit notifications` | pending | Cache/notification tests and measured UI performance. |
| 20 | `fix: enforce snapshot ordering and immutable profile boundaries` | pending | Snapshot stress and immutability tests; 0 B/tick recheck. |
| 21 | `security: validate and minimize privileged control boundaries` | pending | Standard/elevated/alternate-credential Windows operation matrix. |
| 22 | `build: document dependencies and verify signed distribution artifacts` | pending | Provenance, license and signing result; certificate availability may block signing. |
| 23 | `test: record Windows installation controller and performance validation` | pending | Same-revision clean VM, hardware, UI and sustained performance evidence. |
| 24 | `docs: close audit findings with verified remediation evidence` | pending | Fresh whole-branch review and per-finding evidence; unresolved items remain open. |

Task 04 ruling: do not offer duplicate raw-input opt-in because it conflicts with the user's processed-only input requirement. Xbox/XInput remains fail-closed unless a future supported inventory proves the exact related nodes; this may limit output support for some Xbox devices.

Task 05 ruling: disable the download-and-run path because no exact vendor package was independently verified for version, signer, and SHA-256 — this trades one-click installation for opening the official vendor release page — cost if wrong is added manual installation effort; re-enable only after a pinned artifact and protected staging verification are available.
