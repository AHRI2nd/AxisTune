# AxisTune remediation baseline

**Recorded:** 2026-10-26 (Asia/Seoul)
**Source revision:** `e8d9eb7` (`docs: plan complete security and bug remediation`)
**Remediation branch:** `codex/security-remediation`
**Audit:** [2026-10-25 security and bug audit](../audit/2026-10-25-security-bug-audit.md)
**Plan:** [security and bug remediation plan](../superpowers/plans/2026-10-26-security-bug-remediation.md)

## Environment

- OS: Windows 11 Pro, build 26300, x64; process architecture is 64-bit.
- .NET SDK: 10.0.303; MSBuild 18.6.14.
- User: `tsukimori-ahri\ahri2nd`, SID `S-1-5-21-3074344769-95464206-1561043415-1000`.
- Current process integrity: Medium. The Administrators group is present as deny-only, so this session is **not elevated**.
- The restricted command launcher previously reported an F: BitLocker-locked-volume startup error. Repository commands run in the approved workspace and completed; that launcher/storage-environment issue is not evidence of an AxisTune product failure.
- Windows x64 is the only target validated by this baseline. No claim is made for ARM64 or x86.

## Reproducible code baseline

Commands were run from the repository root with `DOTNET_CLI_HOME` set to a task-specific temporary directory, first-time experience disabled, and telemetry disabled.

| Check | Command | Result |
|---|---|---|
| Restore with NuGet audit | `dotnet restore AxisTune.sln -m:1 -p:NuGetAudit=true -p:NuGetAuditMode=all` | Exit 0; all five projects restored; no reported warnings/errors. |
| Release solution build | `dotnet build AxisTune.sln -c Release --no-restore -m:1 --verbosity minimal` | Exit 0; 0 warnings, 0 errors. |
| Full solution tests | `dotnet test AxisTune.sln -c Release --no-build --no-restore -m:1 --logger "console;verbosity=minimal"` | Exit 0; 31 passed, 0 failed, 0 skipped. |
| NuGet vulnerability inventory | `dotnet list AxisTune.sln package --vulnerable --include-transitive --format json` | Exit 0; no vulnerability entries in the returned project inventory. This covers NuGet packages only. |

## Processing performance baseline

The existing ignored, one-off probe at `artifacts/audit-probes/` was run in Release. It warmed `ProcessingProfile.Apply`, then measured one million calls with `GC.GetAllocatedBytesForCurrentThread`.

```text
core-apply-1M-allocated-bytes=0 checksum=302671.7
```

This is a managed-allocation measurement for the Core profile apply path on this machine. It does not measure input polling, engine-thread allocations, native calls, driver latency, UI frame time, or tail latency. Preserve the probe as untracked/ignored local material; do not ship it as product code.

## Other audit probes reproduced

The same isolated probe reported null curve/profile/point failures as `NullReferenceException`, NaN output as non-finite, a close-point clamp as `ArgumentException`, and a raw axis at rest zero mapped to trigger `0.5`. These confirm existing audit observations; they are not passing product behaviors.

## Security and packaging scope

- The NuGet result does not cover SDL3 or other native binaries, ViGEmBus/HidHide kernel drivers, installer tooling, OS configuration, or source provenance. Those require explicit version, publisher/signature/hash, advisories, and compatibility evidence in the owning tasks.
- This baseline did not install or remove drivers, alter HidHide state, register startup, run the installer, exercise an elevated helper, or contact game/controller hardware.
- Signing, clean-VM runtime prerequisites, installer build, real-user ACL behavior, UI/DPI, USB/Bluetooth/Joy-Con/raw-device coverage, and sustained performance remain unverified until their assigned tasks. Do not infer release readiness from the code baseline.

## Baseline disposition

The source revision builds and its existing test suite passes on this Windows x64 medium-integrity environment. Audit findings remain open. Update the traceability table only with evidence and the commit that produced it; use `HardwarePending` or `Blocked` when code checks pass but required system or hardware evidence is unavailable.
