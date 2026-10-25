# AxisTune 보안·버그 전체 개선 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans 또는 superpowers:subagent-driven-development로 작업 단위별 실행한다. 각 Task는 검증 결과를 확인한 뒤 **반드시 별도 커밋**한다. 이 문서 작성은 구현 시작이나 배포 승인을 의미하지 않는다.

**Goal:** 감사 보고서의 25개 항목을 수정하고 11개 보조 위험의 처리 결과를 추적하여, 동일 소스·설치 산출물의 검증 근거로 배포 가능 여부를 판단한다.

**Architecture:** C#/.NET 10, Avalonia, SDL3, ViGEmBus/HidHide 및 Core/Input/Output/App 분리를 유지한다. 입력 스레드의 상태 조정·실패 정리를 명확히 하고, HidHide 변경은 보호된 복구 기록과 소유권을 통해 관리한다. 설치·제거·IPC에는 실제 프로세스와 파일 identity를 검증하는 별도 경계를 두며, 권한 최소화는 Task 21의 실증 결과에 따라 적용한다.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, SDL3, ViGEm/HidHide client, System.Text.Json, xUnit, Windows API, PowerShell, Inno Setup, 수동 GitHub Actions.

**Spec:** [2026-10-25 감사 보고서](../../audit/2026-10-25-security-bug-audit.md), 사용자의 기존 기능 요구와 “각 작업별 검증·커밋” 요청. 폐기된 AGENTS.md 지침은 실행 명세로 사용하지 않는다.

작성일: 2026-10-26 KST. 현재 문서 기준 HEAD는 `b420d65`, 제품 코드 기준은 `53b98b8`이다. 이전 `codex/release-readiness`의 변경은 현재 워크트리에 포함되어 있지 않다.

## Global Constraints

- 앱/트레이 On·Off, X 닫기의 트레이 유지, 트레이 완전 종료, 시작프로그램 설정, 한/영 전환, 마지막 창 크기 복원을 보존한다.
- Windows x64가 최초 검증 대상이다. ARM64/x86은 검증 전에 지원 완료로 표시하지 않는다. SDL3 및 커널 드라이버의 실제 버전도 지원표에 기록한다.
- 입력 지연과 최적화를 우선한다. 정상 상태 Core Apply와 앱 입력 스레드의 관리 힙 할당 목표는 0 B/tick이다. 파일·네트워크·프로세스 열거·로그 포맷·LUT 생성은 실시간 경로에 넣지 않는다.
- 현재 CurveDefinition.DefaultResolution=1024를 유지한다. 이는 구간 1024개/샘플 1025개이며, LUT는 설정 변경 때만 다시 생성한다. UI 프레임마다 생성하지 않는다.
- SDL/가상 패드와 정상 종료 정리는 엔진 스레드에서 수행한다. UI는 요청을 보내고 실제 상태를 표시한다. 요청 On을 실제 출력 연결로 오인하지 않는다.
- 공유 HidHide의 기존 목록·활성 상태와 다른 앱의 변경을 보존한다. 드라이버 자체는 앱 제거 시 삭제하지 않는다. Raw Input을 포함한 모든 게임 접근 차단을 보장하지 않는다.
- 사용자 프로파일·설정은 기본 보존한다. 삭제는 제거 화면의 명시적 선택으로 제공하고 선택한 사용자 범위에만 적용한다.
- 설정/프로파일 JSON, IPC 메시지, 프로세스 등록 정보, 업데이트 URL, 다운로드 파일을 권한 있는 동작의 무검증 지시로 사용하지 않는다.
- P1은 코드·자동 검증·실기 항목을 분리 추적한다. 하드웨어·인증서·도구 부족으로 미실행한 항목을 통과나 해결 완료로 바꾸지 않는다.
- 자동 push 빌드·자동 공개 Release 게시를 추가하지 않는다. 공개 게시와 실제 사용 PC의 드라이버 설치/설정 변경은 최종 산출물 검토 후 진행한다.

## 작업별 커밋·검증 규칙

1. **Task 01~24 각각 최소 한 개의 독립 커밋을 만든다.** 기본은 Task 하나=커밋 하나이며, 필요한 코드·관련 테스트·문서를 함께 넣는다. 서로 다른 Task를 하나의 대형 커밋으로 합치지 않는다.
2. 단계가 커지면 `T15-a`, `T15-b`처럼 범위·선행조건·검증·커밋을 문서에 먼저 추가한다. 단순 문서/설정 변경을 위해 구현을 그대로 복제하는 테스트는 만들지 않는다.
3. 동작 변경은 관련 실패 사례→원인 확인→수정→통과 순으로 검증한다. 기존 구현 때문에 테스트가 이미 통과하면 새 결함을 잡는 사례로 조정한다. 실패를 보기 위해 제품 코드를 임의로 훼손하지 않는다.
4. 각 Task의 **대상 검증**을 실행한다. 공유 Core/엔진/저장 계약을 변경한 Task는 전체 솔루션 빌드·테스트까지 수행한다. 문서만 변경한 Task는 문서 링크·추적표·diff 검증으로 충분하다.
5. 공통 코드 검증 `V-CODE`: `dotnet build AxisTune.sln -c Release --no-restore -m:1 --verbosity minimal`, 이어서 `dotnet test AxisTune.sln -c Release --no-build --no-restore -m:1 --logger "console;verbosity=minimal"`. 경고/오류 0, 실패 0과 종료 코드 0을 확인한다. 실제 테스트 수를 기록하고 과거 31/88개 수치를 완료 조건으로 고정하지 않는다.
6. `V-FOCUS`: Task가 지정한 클래스만 `dotnet test <test-project> -c Release --no-restore --filter FullyQualifiedName~<Class>`로 확인한다. 의미 있는 새 변경·실패·통합 우려가 없으면 같은 테스트를 반복하지 않는다.
7. `V-DOC`: 상대 문서 링크와 소스 경로 존재, 감사 항목 대응, 의존 순서, `git diff --check`와 스테이징된 파일을 검사한다. `git add .`로 개인 파일·실험 산출물을 섞지 않는다.
8. 검증 후 해당 Task의 파일만 stage하고 지정 메시지로 commit한다. `git status --short`, commit SHA, 실행 명령/환경/결과를 기록한다. 빌드 실패·실기 미실행은 명시하고 성공 커밋 설명으로 숨기지 않는다.
9. 각 완료 기록은 `Task ID / 감사 ID / commit / 검사 명령 / 결과 / 실기 상태 / 남은 문제`를 가진다. `docs/validation/`을 사용해 기존 `[Rr]elease/` ignore 패턴과 충돌하지 않게 한다.
10. 구현 브랜치는 계획 문서 커밋을 포함한 HEAD에서 `codex/security-remediation`으로 만든다. 기존 변경이 있으면 보존한다. 작업 완료 전 push·merge·Release 생성은 하지 않는다.

## 기존 안정화 코드 재사용

아래 커밋은 재사용 후보이며 새 감사에 대한 완료 증거가 아니다. `git show`로 필요한 변경을 검토하고 소유 Task 안에서 관련 patch를 적용한다. 전체 브랜치를 무조건 merge/cherry-pick해 새 결함을 덮지 않는다. 재사용 후에도 해당 Task 검증을 수행하며, 원본 SHA를 완료 기록에 남긴다.

| 후보 커밋 | 재사용 Task | 추가로 확인할 빈틈 |
|---|---|---|
| 65e9c33 | 01 | 현재 워크트리/환경으로 기준선 갱신 |
| 98bb920 | 02 | 종료 실패 UI, 부분 연결 자원, 실제 연결 상태 |
| 70ee63a | 03 | 사용자 쓰기 가능한 복구 파일을 권한 있는 정리 지시로 신뢰하지 않기; 다중 세션 |
| c06458b | 04 | 실제 설치 드라이버의 CLI 형식/기능, 목록 등록과 게임 차단 구분 |
| 8d3d0c6 | 05, 06 | 실제 공식 파일 해시·서명 재확인, 임시 디렉터리 ACL, 종료 중 설치 수명 |
| 5defc3d | 07, 08 | raw 핸들 잔류, 진동 epoch, 동일 장치 식별 모호성 |
| c2c613c | 14 | 경로 문자열 비교 외 실제 ACL/reparse 확인, 실제 계정/로그인 검증 |

## 파일·책임 경계

- `AxisTune.Core`: 유한 수치·축/커브 불변식, raw 축 보정, 불변 프로파일, DTO 구조 검증.
- `AxisTune.Input`: SDL 장치 핸들 단일 모드, 핫플러그·identity·진동. OS 조회는 장치 변경 시 수행한다.
- `AxisTune.Output/HidHide`: 안전한 타깃 해석, 앱 소유 변경, 보호된 복구 기록과 복구 조정. 별도 정리 도구도 같은 복구 코드를 사용한다.
- `AxisTune.App/Services`: 엔진, 설정 저장, 다운로드/검증/설치 수명, 시작 등록, IPC/인스턴스 경계. 큰 서비스는 정책·OS 어댑터·상태 모델로 분리한다.
- 새 `AxisTune.Maintenance`: UI/SDL 초기화 없이 설치 대상 인스턴스 종료·HidHide 복구·앱 소유 시작 등록 정리를 수행한다. 구버전 앱의 미지원 CLI에 의존하지 않는다.
- 새 `AxisTune.App.Tests`: 엔진/저장/업데이트/설치 상태를 fake 경계에서 검증한다. 실제 시스템을 바꾸는 검사는 별도 opt-in Windows 통합 검사로 분리한다.
- `docs/validation/`: 명령·환경·지원/실기 표·성능·서명·최종 추적 결과. 측정/실험 도구는 설치 패키지에 포함하지 않는다.

## Review Focus

- 같은 장치를 여러 AxisTune 세션과 다른 리매퍼가 함께 사용할 때 한 세션의 종료가 다른 소유자의 숨김을 해제하지 않는가? → T03, T23.
- 파일 검증 후 실행 전·종료 중·구버전 업그레이드 중에도 검증된 파일만 실행하고 복구 수단을 유지하는가? → T05, T06, T15.
- 다른 관리자 자격 증명, PID 재사용, 다른 세션, 유사 경로가 있어도 올바른 계정과 설치만 조작하는가? → T13~15, T21.
- 캡처 콜백 도착 전 프로파일/장치/모드를 바꿔도 이전 입력이 새 상태를 덮어쓰지 않는가? → T09.
- 저장 파일의 null·NaN·밀집 점·역전 범위·쓰기 실패와 수정 직후 종료가 앱 재시작 또는 데이터 손실로 이어지지 않는가? → T10~12, T20.

## 실행 순서

기본 순서는 `01 → 02 → 03 → 04 → 05 → 06 → 07 → 08 → 09 → 10 → 11 → 12 → 13 → 14 → 15 → 16 → 17 → 18 → 19 → 20 → 21 → 22 → 23 → 24`다. T16의 CI 입력 수정과 T17 업데이트는 독립 작업으로 병행할 수 있으나 파일 편집·빌드/restore 공유 충돌을 피한다. 병행 여부와 무관하게 검증·커밋은 Task별로 기록한다.

---

## Task 01: 기준선과 추적표 확정

**대응:** 모든 감사 항목의 기반. **Files:** 새 `docs/validation/baseline.md`, `docs/validation/remediation-tracker.md`; 기존 솔루션·감사 보고서 읽기.
**Interfaces:** 추적 상태는 `Open / CodeVerified / HardwarePending / Blocked / Closed`로 구분한다. 확정 결함과 조건부 위험을 같은 “수정 완료”로 묶지 않는다.

- [ ] SDK/OS/계정 종류/아키텍처와 31개 테스트·0 B Core 기준선을 현재 환경에서 기록한다. F: BitLocker 때문에 sandbox launcher가 실패하는 환경 문제와 제품 실패를 구분한다.
- [ ] 감사 F01~F25와 보조 G01~G11의 담당 Task·검증·상태·커밋 칸을 만든다. 기존 후보 커밋과 현재 파일의 차이/추가 누락을 기록한다.
- [ ] restore·기본/직렬 build·전체 test를 확인한다. NuGet 직접/전이 취약점, native/커널 드라이버 별도 검사의 범위를 기록한다. 필요 없는 패키지 일괄 업데이트를 하지 않는다.
- [ ] 문서 V-DOC 및 기준선 명령 종료 코드를 확인한다. **Commit:** `docs: establish remediation baseline and issue traceability`.

## Task 02: 엔진 실패·종료·On 의도 상태 정리

**대응:** F08, F09, F10. **선행:** 01.
**Files:** 수정 `AxisTune.App/Services/TuningEngine.cs`, `EngineStatus.cs`, `App.axaml.cs`, `AxisTune.Output/ViGem/VirtualXboxController.cs`; 새 `EngineDependencies.cs`, `AxisTune.App.Tests/EngineLifecycleTests.cs`, 테스트 프로젝트/솔루션 등록.
**Interfaces:** `IEngineInput.Read(ref XboxOutputState) -> bool`, `IEngineOutput.Submit(in XboxOutputState) -> void`, `TuningEngine.Stop(TimeSpan timeout) -> EngineStopResult`. `EngineStopResult`는 Completed/TimedOut/Failed를 구분한다. `EngineStatus`는 RequestedEnabled와 실제 InputAttached/OutputConnected/Failure를 구분한다.

- [ ] `EnableWithoutDevice_SelectionConnectsOutput`, `InitializeFailure_AllowsRetry`, `ReadOrSubmitFailure_ReleasesResources`, `ConnectPartialFailure_DisposesClient`, `StopTimeout_PreservesThreadAndWake`의 실패 사례를 작성한다.
- [ ] 초기화부터 finally까지 수명 경계를 감싼다. 연결 중간 실패의 client/pad를 즉시 정리한다. 요청 On·선택·모드 변화 때 `ReconcileOutputState()`를 호출하고 Active는 실제 연결 때만 표시한다.
- [ ] neutral 전송·진동 중단·출력 분리·숨김 복원을 각각 시도한다. 종료 시간 초과 시 스레드/대기 핸들을 보존하고 UI 종료 완료로 처리하지 않는다. _isExiting/_engineShutDown은 실제 결과에 맞춰 재시도 가능하게 한다.
- [ ] V-FOCUS `EngineLifecycleTests`, V-CODE. **Commit:** `fix: make engine lifecycle and shutdown state reliable`.

## Task 03: HidHide 소유권·보호된 복구 저널

**대응:** F04, F05, G05의 보호 저장 기반. **선행:** 02.
**Files:** 수정 `AxisTune.Output/HidHide/HidHideController.cs`; 새 `HideSession.cs`, `FileHideRecoveryStore.cs`, `RecoveryCoordinator.cs`, `AxisTune.App.Tests/HidHideOwnershipTests.cs`.
**Interfaces:** `IHideRecoveryStore.Load() -> HideRecoveryRecord?`, `Save(HideRecoveryRecord) -> void`, `Clear() -> void`; `RecoveryCoordinator.Recover(InstallIdentity install, SessionIdentity? session) -> RecoveryResult`. `InstallIdentity(InstallationId, CanonicalInstallRoot)`와 `SessionIdentity(UserSid, SessionId, Pid, StartTimeUtcTicks)`를 정의하고 T13~15에서도 사용한다. 저널은 원래 상태와 실제 추가/복원 대기 항목을 포함한다.

- [ ] 기존 활성 상태/차단/허용 항목 보존, 부분 추가/삭제 실패, 외부 목록 변경, 반복 복원, 동일 장치 다중 세션의 실패 사례를 작성한다.
- [ ] 변경 의도를 먼저 원자적으로 기록한다. 새 저널은 설치 시 만든 `%ProgramData%\AxisTune\Recovery`의 보호된 DACL 아래 설치/SID/세션별로 둔다. 일반 사용자가 고친 AppData JSON을 관리자 정리 지시로 신뢰하지 않는다. 기존 파일은 내용·경로 검증 후 제한적으로 마이그레이션한다.
- [ ] 앱 세션 간 변경은 보호된 조정 경계로 직렬화하고 공유 소유 항목은 마지막 앱 소유자가 종료할 때 정리한다. 드라이버 API가 외부 앱의 논리적 소유자를 제공하지 않는 한계도 문서화한다. 외부 변경/불확실성이 있으면 전역 비활성화를 보수적으로 보류한다.
- [ ] 실패 항목을 영구 기록에서 지우지 않고 재시도한다. 원래 있던 whitelist는 보존하고 앱이 추가한 경로만 정리한다. 비정상 종료 순간의 즉시 복원을 보장하지 않는다.
- [ ] V-FOCUS `HidHideOwnershipTests`, V-CODE, VM의 ACL/다중 세션 검사. **Commit:** `fix: preserve HidHide ownership and durable recovery state`.

## Task 04: 안전한 숨김 타깃과 가상 출력 차단 정책

**대응:** F06, F07, G02. **선행:** 03.
**Files:** 수정 `DeviceLocator.cs`, `HidHideController.cs`, 엔진/EngineStatus, `Localization/Strings.cs`, `README.md`; 새 `HideTargetTests.cs`, `HideOutputPolicyTests.cs`.
**Interfaces:** `ResolveHideTargets(DeviceIdentity device) -> HideTargetResolution`; `ConfigureHide(...) -> HideApplyResult`의 상태는 Unsupported/Failed/Configured다. Configured는 게임의 접근 차단을 확인했다는 뜻이 아니다.

- [ ] HID만 필요한 장치·같은 컨트롤러의 XInput base/XUSB·다른 복합 기능/BT 공유 부모 제외·역방향 앱 목록 모드·부분 적용 실패를 검증한다.
- [ ] 일반 DirectInput은 정확한 HID 노드만 사용한다. XInput은 실제 설치된 공식 CLI/장치 인벤토리에서 연결 관계가 확인된 경로만 추가한다. CLI 기능/JSON이 지원되지 않으면 안전하게 Unsupported로 처리한다.
- [ ] 앱 허용→타깃 적용→설정 read-back→가상 연결 순서를 사용한다. 실패 시 기본 출력은 Off이며, 중복 입력 허용은 저장되는 명시적 opt-in이다. On/Off·슬롯·숨김 상태는 실제 상태에서 파생한다.
- [ ] README의 “XInput은 항상 숨길 수 없다”와 “게임에는 항상 가상 입력만 보인다” 단정을 수정한다. Raw Input과 장치 stack 재생성 한계를 표시한다.
- [ ] V-FOCUS 두 클래스, V-CODE, 실제 게임/API 검사는 T23. **Commit:** `fix: restrict hide targets and gate unhidden virtual output`.

## Task 05: 드라이버 패키지 신뢰와 파일 교체 방지

**대응:** F01, F02, G01 일부. **선행:** 03.
**Files:** 분리 `DriverInstaller.cs`; 새 `DriverPackagePolicy.cs`, `AuthenticodeVerifier.cs`, `InstallerStagingStore.cs`, `DriverPackageSecurityTests.cs`.
**Interfaces:** `VerifiedInstallerPackage`는 검증 서비스만 생성한다. `VerifyAsync(DriverPackage package, CancellationToken) -> PackageVerificationResult`는 Ready/Rejected/Unavailable를 구분하며 열린 파일 lease를 Ready 결과에 포함한다.

- [ ] 잘못된 버전/자산/아키텍처/확장자/host/scheme·미서명·게시자 불일치·해시 불일치·redirect·경로 이탈·재분석 지점·교체 시도를 검사한다. 검증되지 않은 결과는 실행기로 전달할 수 없게 한다.
- [ ] 공식 릴리스에서 실제 패키지를 내려받아 SHA-256·WinVerifyTrust 신뢰 체인·게시자를 독립 확인한 버전만 policy에 고정한다. 기존 커밋의 제3자 해시를 검증 완료로 간주하지 않는다. 검증할 수 없으면 인앱 실행을 비활성화하고 공식 링크를 제공한다.
- [ ] 설치 시 생성하고 소유자/DACL을 확인한 `%ProgramData%\AxisTune\InstallerCache` 아래 임의 디렉터리를 만든다. 사용자 소유로 선점된 루트는 재사용하지 않는다. CreateNew·정규화된 최종 경로·파일 ID·reparse/hardlink 정책을 확인한다.
- [ ] 최대 100 MiB 스트리밍, 다운로드 취소, 검증 후 쓰기/삭제 공유 금지 lease를 유지한다. 해시·서명·실행은 동일 파일 identity를 사용한다. 검증 결과가 UI로 돌아오는 동안 파일을 교체할 수 없어야 한다.
- [ ] V-FOCUS `DriverPackageSecurityTests`, V-CODE, 서로 다른 무결성 수준의 VM 파일 쓰기/교체 검사. **Commit:** `fix: authenticate and protect staged driver packages`.

## Task 06: 설치 프로세스 수명과 앱 종료 취소

**대응:** F19, F01/02 수명 보완. **선행:** 05.
**Files:** 수정 `DriverInstaller.cs`, `DriverStatusViewModel.cs`, `App.axaml.cs`, 드라이버 탭/Strings; 새 `DriverInstallModels.cs`, `InstallerProcessRunner.cs`, `DriverInstallationTests.cs`.
**Interfaces:** `InstallAsync(DriverKind, IProgress<DriverInstallProgress>?, CancellationToken) -> Task<DriverInstallResult>`; 상태 Success/Cancelled/RebootRequired/VerificationFailed/Busy/Unsupported/Failed. 실행기는 `VerifiedInstallerPackage`만 받는다.

- [ ] 앱 전체에서 설치 하나만 진행한다. 프로세스 종료를 비동기로 기다린 후 재탐지한다. 패키지의 공식 코드와 0·1602·1223·3010·1641·그 밖의 실패를 검토해 매핑한다. CreateProcess/ShellExecute의 취소 예외도 Cancelled로 처리한다.
- [ ] 다운로드 단계만 취소 버튼을 제공하고 종료 때 다운로드 취소 완료를 기다린다. 실행된 설치기는 강제로 죽이지 않는다. 설치 중 앱 완전 종료 요청에는 최대 10초 비동기 대기 후 앱을 종료할 수 있게 하며, 보호된 cache에 job ID·파일 identity·설치 PID/시작 시각의 정리 대기 기록을 남긴다. 앱 종료 후에도 cache DACL로 파일 교체를 막고, 다음 시작/유지관리 도구는 해당 설치 프로세스 종료를 확인한 뒤에만 자기 cache를 지운다. 실행 전 파일 lease는 반드시 유지한다.
- [ ] 성공 코드라도 실제 드라이버 재탐지가 실패하면 설치됨으로 단정하지 않는다. 재부팅 필요·실패·취소를 한/영으로 구분한다.
- [ ] V-FOCUS `DriverInstallationTests`, V-CODE; 취소/재부팅/offline/종료 코드는 fake와 깨끗한 VM을 구분 기록한다. **Commit:** `fix: await driver installations and report exact outcomes`.

## Task 07: 입력 모드 전환과 실제/가상 패드 식별

**대응:** F11, F12. **선행:** 02.
**Files:** 수정 `AxisTune.Input/Sdl/SdlGamepadService.cs`, `DetectedGamepad.cs`, Output의 가상 identity 조회, 엔진; 새 `InputModeTests.cs`, `VirtualDeviceIdentityTests.cs`.
**Interfaces:** `OpenDevice(DeviceIdentity, InputMode) -> OpenResult`; 성공 후 AutoGamepad/RawJoystick 핸들 중 정확히 하나만 존재한다. 가상 여부는 PnP ancestry/소유 가상 identity 근거를 포함한다.

- [ ] raw→auto, auto→raw, 서로 다른 장치 변경, 새 장치 열기 실패 시 이전 핸들 잔류가 없는지 검사한다.
- [ ] OpenGamepad/OpenJoystick 모두 이전 두 핸들을 정리한다. 실제 Xbox 360의 045E:028E는 목록에 남기고 가상 버스가 확인된 장치만 제외한다. 식별 불명확 시 VID/PID만으로 제거하지 않는다.
- [ ] OS identity 조회는 열거/이벤트 때 캐시하고 입력 틱에서는 수행하지 않는다.
- [ ] V-FOCUS 두 클래스, V-CODE; 실제 Xbox 360/호환 패드 실기는 T23. **Commit:** `fix: enforce one input mode and identify virtual devices safely`.

## Task 08: 핫플러그·재연결·진동 종료

**대응:** F13, F14. **선행:** 02, 03, 07.
**Files:** 수정 SDL 서비스/DetectedGamepad/엔진/AppSettings/MainViewModel; 새 `DeviceSelectionPolicy.cs`, `DeviceLifecycleTests.cs`, `RumbleLifecycleTests.cs`.
**Interfaces:** SDL 이벤트를 엔진 스레드에서 소비한다. `DeviceIdentity`는 세션 instance ID와 재연결 stable key를 구분한다. `RumbleEpoch`는 출력 연결/장치 수명이 바뀔 때 갱신한다.

- [ ] 연결/분리 시 목록 갱신을 합치고, 분리 시 진동 0·pending 제거·neutral·가상 분리·해당 숨김 세션 복원을 수행한다. On 의도는 보존한다.
- [ ] serial 또는 확인된 transport/path identity로 같은 장치를 찾는다. 불안정한 ID나 이름만으로 동일 모델을 추측하지 않는다. 여러 후보면 선택을 요구한다. 과거 LastDeviceInstanceId는 세션 힌트로만 마이그레이션한다.
- [ ] Off·장치 교체·오류 뒤 이전 epoch의 진동 콜백을 무시한다. 0 강도를 보낸 뒤 실제 장치 핸들을 닫는다. raw 개수 조회 실패/분리도 정상 입력으로 취급하지 않는다.
- [ ] V-FOCUS 두 클래스, V-CODE; USB/BT·Joy-Con·여러 세션과 실제 진동은 T23. **Commit:** `fix: reconcile hotplug selection and stop stale rumble`.

## Task 09: 캡처 세션과 활성 매핑 적용 주체 정리

**대응:** F17. **선행:** 07, 08.
**Files:** 수정 `MappingViewModel.cs`, `MainViewModel.cs`, `TuningEngine.cs`, `CapturedInput.cs`; 새 `MappingCaptureTests.cs`.
**Interfaces:** `CaptureTicket`과 `CaptureCompletion(Ticket, Input, EndReason)`를 사용한다. MainViewModel/활성 세션만 엔진 매핑을 적용하며 MappingViewModel은 편집 결과를 발행한다.

- [ ] 프로파일·장치·모드 전환 및 새 바인딩 시작 시 기존 캡처를 취소하고 generation을 올린다. 늦은 성공/취소 콜백은 현재 ticket과 일치할 때만 반영한다.
- [ ] 이전 MappingViewModel이 직접 RequestSetMapping으로 새 프로파일을 덮어쓰는 경로를 제거한다. 현재 비활성 모드에서는 캡처 완료가 수동 매핑을 재활성화하지 못하게 한다.
- [ ] `SwitchProfileWhileCapturing_IgnoresOldResult`, `DisableMappingWhileCapturing_StaysAutomatic`, `OldCancel_DoesNotClearNewCapture`와 잘못된 종류/잡음 입력을 검사한다.
- [ ] V-FOCUS `MappingCaptureTests`, V-CODE. **Commit:** `fix: scope binding capture to the active mapping session`.

## Task 10: 설정/프로파일 스키마 검증과 손상 복구

**대응:** F15, G08의 외부 데이터 검증. **선행:** 09.
**Files:** 수정 Core ProfileDto/ProfileSerializer, App의 두 Store/MainViewModel; 새 `ProfileValidator.cs`, `SettingsValidator.cs`, `DocumentLoadResult.cs`, `ProfileValidationTests.cs`.
**Interfaces:** `ValidateAndNormalize(ProfileDocumentDto?) -> ProfileValidationResult`; `Load() -> DocumentLoadResult<T>`는 Loaded/RecoveredDefault/AccessFailed를 구분한다. `SchemaVersion=2`를 도입하고 버전 없는 현재 JSON은 v1 legacy로 읽는다. v2보다 높은 버전은 읽기 전용 오류로 처리해 덮어쓰지 않는다.

- [ ] 감사에서 재현한 Profiles:[null], Curve:null, Points:[null,...], Axes:null과 mapping 목록 null, 미지원 enum, 중복/빈 ID를 검증한다. 위험한 구조는 런타임 변환 전에 막는다.
- [ ] 파일 크기 상한 4 MiB, 프로파일 128개, 곡선 점 256개, 매핑 항목 1024개를 초기 상한으로 두고 UI에서도 초과 생성/가져오기를 알린다. 실제 요구로 변경하면 상한·테스트를 함께 바꾼다.
- [ ] SettingsValidator도 언어 enum·탭 인덱스 0~3·유한 창 크기를 검증한다. 창 복원은 현재 XAML 기본/최소 크기와 모니터 working area/DPI를 함께 고려해 접근할 수 없는 크기를 복원하지 않는다. 손상 원본은 가능한 경우 고유 백업으로 보존하고 기본 문서로 시작한다. 읽기 거부와 손상 파일을 구분하고, 원본을 곧바로 기본값으로 덮지 않는다. 미지원 미래 스키마는 데이터 손실 없이 거부한다.
- [ ] V-FOCUS `ProfileValidationTests`, V-CODE. **Commit:** `fix: validate profile documents before runtime loading`.

## Task 11: 축/커브 불변식과 generic 축 보정

**대응:** F18, F22, G08. **선행:** 10.
**Files:** 수정 Core AxisConfig/CurveDefinition/ProfileSerializer/ControllerMapping DTO, AxisTuningViewModel/CurveEditor/매핑 UI; 새 `RawAxisCalibration.cs`, `AxisInvariantTests.cs`, `RawCalibrationTests.cs`, `CurveEditingTests.cs`.
**Interfaces:** `MinimumSpan=0.001f`, `MinimumPointGap=0.001f`. Core 생성자는 잘못된 설정을 거부하고 파일 validator는 안전한 기본 축/곡선으로 복구해 경고한다. nonfinite raw 입력은 invert 전후와 무관하게 neutral 0을 반환한다.

- [ ] min/max는 [0,1] 안에서 `max-min >= 0.001`, deadzone은 각 [0,1), `inner+outer <= 0.999`를 유지한다. UI의 유효 bound를 서로 연동하고 Core에서도 같은 규칙을 검사한다.
- [ ] 곡선 X 순서·유한 좌표·최소 간격·끝점 X=0/1을 검증한다. 이웃 사이 편집 가능한 공간이 없으면 이동을 무시/정규화하고 Math.Clamp에 역전 구간을 넘기지 않는다. 기존 사용자 Y 끝점 편집 의도는 보존한다.
- [ ] raw 축에는 full signed range/positive half/negative half/rest-maximum 보정 모드를 둔다. `RawAxisCalibration.Normalize(short raw) -> float`는 rest를 정확히 0으로 만든다. rest=0 트리거를 0.5로 고정 변환하지 않는다. 기존 매핑은 legacy 모드를 유지하고 변경을 안내한다.
- [ ] 0-rest/-32768-rest, 반전, 포화, NaN/Infinity, 중복·밀집 점, 역전 범위와 경계 단조성을 검사한다. V-FOCUS 세 클래스, V-CODE. **Commit:** `fix: enforce axis invariants and calibrate raw mappings`.

## Task 12: 원자 저장·실패 알림·완전 종료 flush

**대응:** F16. **선행:** 02, 10, 11.
**Files:** 수정 SettingsStore/ProfileDocumentStore/MainViewModel/App; 새 `AtomicJsonStore.cs`, `PersistenceCoordinator.cs`, `PersistenceTests.cs`.
**Interfaces:** `SaveAsync<T>(T snapshot, CancellationToken) -> SaveResult`; `FlushPendingAsync() -> SaveResult`. 저장 요청에는 immutable snapshot/version을 붙여 오래된 작업이 최신 파일을 덮지 못하게 한다.

- [ ] 같은 디렉터리 임의 temp→flush→원자 교체·백업을 사용한다. 파일/저장 오류를 사용자에게 알리고 기존 정상 파일을 보존한다. 권한 있는 저널 T03도 동일한 원자성 원칙을 적용한다.
- [ ] 정상 완전 종료는 400ms 디바운스를 기다리지 않고 최신 프로파일을 flush한 뒤 엔진/창을 종료한다. X의 트레이 숨김은 백그라운드 저장을 유지한다. 저장 실패에는 재시도/오류 확인을 제공한다.
- [ ] 쓰기 중 오류·강제 중단·빠른 연속 편집·수정 후 400ms 이내 Exit·여러 세션의 저장 충돌을 검사한다. 세션 충돌은 잠금/충돌 알림으로 드러내고 마지막 쓰기 승리로 숨기지 않는다.
- [ ] V-FOCUS `PersistenceTests`, V-CODE. **Commit:** `fix: persist settings atomically and flush pending edits`.

## Task 13: 인스턴스 identity와 인증된 IPC

**대응:** F03 기반, G05. **선행:** 02, 03, 12.
**Files:** 수정 Program/App; 새 `InstanceRegistration.cs`, `InstanceIdentity.cs`, `InstanceIpc.cs`, `InstanceIdentityTests.cs`.
**Interfaces:** `InstanceIdentity(Pid, StartTimeUtc, FinalExePath, FileId, UserSid, SessionId, InstallId)`. IPC 메시지는 ShowWindow/Quit 두 verb와 protocolVersion만 가진다. Quit 결과는 엔진/저장 정리 완료와 시간 초과를 구분한다.

- [ ] 고정 named mutex가 존재한다는 사실만으로 다른 AxisTune라고 판단하지 않는다. 보호된 세션 등록과 OS의 실제 process token/path/start time을 검증하고 nonce가 있는 endpoint와 peer를 인증한다.
- [ ] pipe/local IPC는 원격 접속을 거부하고 SID/세션·프로세스 identity·DACL을 확인한다. JSON 등록 파일은 열거 힌트이며 종료 권한의 유일한 근거가 아니다. 낮은 권한의 이름 선점으로 elevated 앱을 오인하게 하지 않는다.
- [ ] 시작 중 중복 요청, stale record, PID 재사용, 다른 설치·세션·계정, 무응답 서버, 잘못된 protocol·과대 메시지를 검사한다. V-FOCUS `InstanceIdentityTests`, V-CODE; 실제 DACL/무결성 검사 T21/T23.
- [ ] **Commit:** `fix: authenticate instance identity and local control messages`.

## Task 14: 자동 시작·계정·보호 설치 경로

**대응:** F20. **선행:** 13.
**Files:** 수정 StartupManager/AppSettings/MainViewModel/Strings; 새 `StartupTaskStore.cs`, `StartupRegistrationTests.cs`.
**Interfaces:** `SetEnabled(bool) -> StartupRegistrationResult`, `GetStatus() -> StartupRegistrationStatus`. 현재 관리자 앱에는 SID별 대화형 최고 권한 로그인 작업을 사용하고 암호를 저장하지 않는다. T21에서 일반 권한 UI로 전환되면 같은 인터페이스의 일반 권한 시작 방식으로 교체한다.

- [ ] 등록 대상 사용자와 실제 셸/프로세스 SID를 확인한다. 다른 관리자 자격 증명 사용을 숨기지 않고, 안전하게 대상 사용자를 확인할 수 없으면 등록을 거부한다. 설정은 UI 사용자의 프로파일 범위를 유지한다.
- [ ] 보호된 설치 경로의 최종 파일/부모 경로·ACL·owner·reparse를 검증한다. Program Files라는 문자열만으로 사용자 쓰기 가능한 실행 파일을 최고 권한 작업에 등록하지 않는다.
- [ ] 새 등록과 read-back 확인 후 기존 HKCU Run을 제거한다. 실패 시 신규 변경을 되돌리고 toggle/저장 값을 정확히 복원한다. Off는 해당 사용자의 앱 소유 작업만 지운다. 제거용 `RemoveOwnedRegistration(InstallIdentity, string userSid) -> StartupRegistrationResult`를 제공해 helper 자신의 HKCU와 대상 사용자 범위를 혼동하지 않는다.
- [ ] 등록 거부/정책 제한·legacy 이전 실패·표준/관리자·UAC 다른 계정·업그레이드 경로를 검사한다. V-FOCUS `StartupRegistrationTests`, V-CODE; 실제 로그온은 T23.
- [ ] **Commit:** `fix: bind startup registration to verified user and installation`.

## Task 15: 설치·제거용 독립 유지관리 도구

**대응:** F03, F05, F20 정리 경로. **선행:** 03, 06, 12~14.
**Files:** 새 `AxisTune.Maintenance/` 프로젝트 및 `InstanceShutdownCoordinator.cs`, `MaintenanceExitCodes.cs`, `MaintenanceTests.cs`; 수정 솔루션, Inno script. UI 앱에 복구 전용 CLI가 있으면 같은 coordinator를 호출한다.
**Interfaces:** `StopAndRecover(ValidatedInstallTarget) -> MaintenanceResult`; 종료 코드는 0=완료, 10=대상 종료 실패/시간 초과, 11=HidHide 복구 대기, 12=권한/identity 검증 실패, 13=시작 등록 정리 실패로 고정한다. 인자는 installer의 검증된 설치 정보로 제한한다.

- [ ] 새 installer에 현재 버전의 독립 helper를 포함해 구버전 앱의 미지원 `--recover`/`--stop` 인자를 실행하지 않는다. helper와 필요한 파일을 보호된 staging에 추출하고 무결성/게시자를 확인한 후 절대 경로로 실행한다. helper는 UI/SDL을 초기화하지 않는다.
- [ ] 같은 이름 후보를 찾더라도 실제 이미지 경로·파일 identity·PID 시작 시각·세션을 확인한다. 정상 Quit를 보내 5초 bounded wait 후 재검증한 살아 있는 process handle만 강제 종료한다. 자식 프로세스 전체 이름 기반 종료는 하지 않는다. 강제 종료 뒤 2초 내 종료 확인 실패를 명시한다.
- [ ] 다른 세션도 열거하며 권한 거부를 무시하지 않는다. 모든 관련 앱 세션 종료를 확인한 뒤 T03의 보호된 저널에서 해당 설치의 소유 변경을 복구한다. 사용자 쓰기 가능한 임의 복구 파일/프로세스 경로 인자는 거부한다.
- [ ] 복구 실패 시 삭제를 시작하지 않고 재시도/중단/수동 복구 절차를 제공한다. 실제 반환 코드와 파일 잠금을 확인한다. 업데이트는 시작 등록을 보존하고 제거는 설치 action 경로·principal SID가 일치하는 앱 소유 등록/whitelist/바로가기를 정리한다. 대상 SID는 보호된 설치 기록과 OS에서 확인하고 helper의 HKCU를 대상 사용자로 간주하지 않는다. 오프라인 사용자 hive 등 접근할 수 없는 등록은 조용히 성공 처리하지 않고 남은 항목·재시도 조건을 보고한다. 설정 삭제는 기본 해제된 선택이다.
- [ ] 다른 경로·PID 재사용·실행 중 제거·무응답 UI·구버전·다른 사용자·복구 실패를 검사한다. V-FOCUS `MaintenanceTests`, V-CODE, helper publish+Inno 컴파일; 실제 설치 행렬 T23.
- [ ] **Commit:** `fix: scope installer shutdown and recover owned driver state`.

## Task 16: 수동 CI 입력·런타임·설치 산출물

**대응:** F21, G03. **선행:** 15.
**Files:** 수정 `.github/workflows/build-installer.yml`, Inno; 새 `build/Validate-Version.ps1`, `build/Build-Installer.ps1`, `build/Validate-Version.Tests.ps1`.
**Interfaces:** 배포 버전은 `major.minor.patch` 숫자 3개, 각 구성요소 0~65534, 정규형(불필요한 선행 0 없음)만 허용한다. 앱 Version/설치 버전/artifact 이름/Release tag에 같은 값을 사용한다.

- [ ] inputs.version을 run 코드에 직접 보간하지 않는다. 환경 변수→형식/길이 검증→인자 데이터로 전달한다. 세미콜론·따옴표·개행·공백·범위 초과를 거부한다. AST 파싱 검증은 실행 공격으로 대체하지 않는다.
- [ ] workflow_dispatch만 유지하고 `permissions: contents: read`, checkout credential 비유지와 검토한 action/tool 버전 고정을 적용한다. 빌드 스크립트의 실패 종료 코드를 다음 단계가 덮지 못하게 한다.
- [ ] self-contained 기본은 유지한다. framework-dependent 선택에는 Windows x64 .NET 10 runtime 감지·공식 설치 안내/검증된 bootstrap 경로 또는 명확한 설치 중단을 제공한다. Avalonia에 불필요한 Desktop Runtime만 유일 필수로 단정하지 않는다.
- [ ] App와 Maintenance를 각각 publish하고 SDL native DLL/필요 파일을 검사한다. 단위 테스트·Inno 컴파일·artifact 해시와 빌드 metadata를 남긴다. 로컬/CI 양쪽 스크립트로 두 publish 모드를 확인한다.
- [ ] V-FOCUS PowerShell 입력 검사, V-CODE, 두 publish+Inno. **Commit:** `fix: validate manual build inputs and installer prerequisites`.

## Task 17: 업데이트 오류·버전·공식 링크 정책

**대응:** F23, G06. **선행:** 10, 16.
**Files:** 수정 UpdateChecker/MainViewModel/DriverInstaller.OpenUrl/Strings; 새 `UpdateCheckResult.cs`, `OfficialLinkPolicy.cs`, `UpdateCheckerTests.cs`.
**Interfaces:** `CheckAsync(CancellationToken) -> Task<UpdateCheckResult>`; 상태 UpdateAvailable/UpToDate/NoRelease/RateLimited/Cancelled/Failed/InvalidVersion. 링크 열기는 검증된 HTTPS 공식 repo release URL만 허용한다.

- [ ] 404·403/429·timeout·오프라인·취소·잘못된 태그를 구분하고 수동 확인에 설명을 표시한다. 오류를 최신 버전으로 표시하지 않는다.
- [ ] 현재 InformationalVersion과 SemVer prerelease/build metadata 정책을 문서화한다. 안정 릴리스만 자동 추천하고 prerelease는 명시적 정책으로 다룬다. 중첩된 조회의 늦은 응답이 최신 결과를 덮지 않게 한다.
- [ ] `http`, `file`, 임의 scheme/host, userinfo, 다른 repo 경로를 거부한다. API 응답이 정상 GitHub라는 이유만으로 ShellExecute 입력을 무제한 신뢰하지 않는다.
- [ ] V-FOCUS `UpdateCheckerTests`, V-CODE. **Commit:** `fix: report update failures and restrict release links`.

## Task 18: 그래프와 실제 정제 출력의 좌표 일치

**대응:** F24. **선행:** 11, 17.
**Files:** 수정 CurveEditor/AxisTuningViewModel/MainViewModel/MainWindow; 새 `CurvePreviewTests.cs`.
**Interfaces:** PreviewInput은 raw 크기, PreviewOutput은 엔진의 실제 processed 값이다. marker는 두 값을 직접 사용하며 순수 커브와 전체 축 변환 그래프 중 무엇을 보여주는지 축/설명에 명시한다.

- [ ] min=0.2/raw=0.2→실제 y=0, 데드존·포화·트리거 invert에서 숫자 출력과 녹색 marker가 같은 결과를 나타내도록 한다. 스틱은 크기 표시와 부호/반전 의미를 구분한다.
- [ ] 렌더가 core 수학을 별도로 다시 구현해 다른 결과를 만들지 않게 한다. 프리뷰 비활성/장치 분리 시 오래된 live 값을 지우거나 비활성 상태로 표시한다.
- [ ] V-FOCUS `CurvePreviewTests`의 좌표/상태 검사, V-CODE, 최소 창 한/영 시각 검사 T23. **Commit:** `fix: align curve preview with processed controller output`.

## Task 19: UI 캐시와 중복 변경 알림 제거

**대응:** F25. **선행:** 18.
**Files:** 수정 CurveEditor/AxisTuningViewModel, 측정상 필요할 때 ControllerView; 새 `CurveCacheTests.cs`, `docs/validation/ui-performance.md`.
**Interfaces:** 곡선 데이터/보간 version 변경 때 LUT를 갱신하고 bounds/DPI 변경 때 geometry를 갱신한다. marker 변경은 캐시를 무효화하지 않는다.

- [ ] 프리셋과 CollectionChanged의 PropertyChanged 구독을 단일 경로로 통일한다. 점의 한 변경이 중복 LUT/프로파일 교체를 발생시키지 않는지 의미 있는 이벤트 횟수로 검사한다.
- [ ] LUT·고정 brush/pen·geometry를 캐시한다. 렌더링에서 설정이 같은데 매번 CurveDefinition/접선 배열을 생성하지 않는다. ControllerView의 텍스트/도형 캐싱은 측정으로 효과가 확인된 범위에 적용한다.
- [ ] idle/움직이는 프리뷰/커브 드래그의 할당·GC·UI 프레임 시간과 엔진 틱을 같은 조건으로 비교한다. UI 최적화가 입력 스레드에 lock/할당을 옮기지 않게 한다.
- [ ] V-FOCUS `CurveCacheTests`, V-CODE, 측정 기록. **Commit:** `perf: cache curve rendering and deduplicate edit notifications`.

## Task 20: 스냅샷 메모리 순서와 불변 객체 경계

**대응:** G09, G08의 수치/공유 상태 보완. **선행:** 02, 11, 19.
**Files:** 수정 엔진 snapshot, Core ProcessingProfile/ControllerMapping/CurveDefinition; 새 `SnapshotConcurrencyTests.cs`, `ImmutableProfileTests.cs`.
**Interfaces:** 단일 writer seqlock의 odd/even 변경에는 Interlocked 장벽을 사용하고, reader는 첫 acquire 뒤 복사→읽기 재배치 방지 barrier→두 번째 version 확인으로 동일한 짝수 snapshot만 수용한다. 실패 시 제한된 재시도 후 false다.

- [ ] 서로 상관된 raw/processed 필드 패턴을 반복 발행해 불가능한 조합이 반환되지 않는지 검사한다. 테스트 통과만으로 메모리 모델 증명이라고 하지 않고 코드 장벽의 이유를 문서화한다.
- [ ] 생성자에 전달한 배열과 IReadOnlyList의 실제 배열 캐스팅으로 runtime profile/mapping이 바뀌지 않게 cold path에서 복사/읽기 전용 노출을 적용한다. 정상 Apply에는 할당을 추가하지 않는다.
- [ ] V-FOCUS 두 클래스와 Core 100만 회 0 B 재확인. T19 전후 snapshot/엔진 p95·p99 영향을 비교한다. **Commit:** `fix: enforce snapshot ordering and immutable profile boundaries`.

## Task 21: Windows 권한 경계 실증과 필요한 최소권한 보완

**대응:** G05, G07, F01/02/03/20의 실제 권한 검증. **선행:** 05, 13~15, 20.
**Files:** 새 `docs/validation/privilege-model.md`, Windows opt-in 통합 검사; 실증에 따라 app.manifest/권한 어댑터 또는 별도 `AxisTune.Broker` 제어 경계.
**Interfaces:** `PrivilegeCapabilityResult`는 SDL/ViGEm 읽기·출력, HidHide 변경, 설치·시작 등록의 표준 사용자 성공/권한 필요/실패를 각각 기록한다. 테스트는 실제 계정/token/최종 경로를 근거로 한다.

- [ ] 깨끗한 VM에서 표준·동일 사용자 승격·다른 관리자 자격 증명·다른 세션·중간/높은 무결성 수준을 확인한다. staging/저널/IPC/시작 경로가 일반 사용자에 의해 바뀌지 않는지 검사한다.
- [ ] 넓은 관리자 UI를 없앨 수 있도록 우선 SDL/Core/ViGEm 정상 경로의 표준 권한 가능성을 확인한다. 가능하면 UI/입력 루프를 asInvoker로 두고 HidHide/설치만 allowlist 명령의 elevated broker로 분리한다. 임의 경로 실행·임의 PID 종료·임의 장치 트리 차단 명령은 허용하지 않는다.
- [ ] broker를 도입할 때 PID/token/session·서명/보호 설치 경로·nonce를 확인하고 고빈도 입력 IPC를 추가하지 않는다. UI 사용자 설정은 UAC 관리자 계정의 AppData로 이동시키지 않는다. 시작 등록은 일반 권한 UI의 사용자 범위로 단순화한다.
- [ ] 표준 권한 ViGEm이 실제로 불가하면 근거를 기록하고 engine/UI 권한 분리 설계를 확정한 뒤 해당 부분을 하위 Task/커밋으로 구현한다. 측정 없이 hot path IPC 또는 새 system service를 도입하지 않는다. 분리 미완료/검증 불가를 해결 완료로 표시하지 않는다. 권한 구조를 바꾸면 T03~06·T13~17의 설치/복구/IPC/로그인/빌드 계약을 함께 갱신하고 관련 검증을 다시 실행한다.
- [ ] 실제 권한 결함이 발견되면 담당 Task 수정 커밋과 재검증을 추가한다. 단순 위험 수용만으로 확정 취약점을 닫지 않는다. **Commit:** `security: validate and minimize privileged control boundaries` (필요한 하위 작업도 각 별도 커밋).

## Task 22: 의존성·서명·지원 문서 확정

**대응:** G01~G04, G02 보완. **선행:** 16, 21.
**Files:** workflow/build scripts, Inno, README/drivers README; 새 `THIRD-PARTY-NOTICES.md`, `docs/validation/dependency-and-signing.md`.
**Interfaces:** 지원표는 실제 OS build·아키텍처·driver/native/client 버전을 포함한다. driver package pin은 T05 검증 기록과 연결한다. 앱 서명과 커널 드라이버 서명은 구분한다.

- [ ] NuGet뿐 아니라 SDL native·ViGEm/HidHide 설치 버전의 보안 공지/EOL·updater 정책을 확인한다. ViGEm 대체 backend는 지원이 실제 깨졌을 때 별도 설계로 전환하며 호환성 실패를 숨기지 않는다.
- [ ] 바이너리·SVG/아이콘의 출처/라이선스와 재배포 고지를 확인한다. 지원/숨김 설명은 T23 실기 결과와 일치시킨다.
- [ ] 게시자 인증서가 준비되면 앱/helper 서명→Inno 패키징→설치/제거기 서명→timestamp/신뢰 체인 검증 순서를 구현한다. 자격 증명은 보호된 secret/서명 서비스로 전달하고 저장소·로그에 넣지 않는다.
- [ ] 인증서 미보유 시 unsigned 내부 테스트 산출물로 구분하고 일반 서명 배포 검증은 Blocked로 남긴다. SmartScreen 무경고를 서명만으로 보장하지 않는다.
- [ ] V-DOC, dependency query, signer verify와 Inno 빌드. **Commit:** `build: document dependencies and verify signed distribution artifacts`.

## Task 23: 설치·컨트롤러·UI·성능 최종 실기

**대응:** F01~F25의 실제 결과, G03/04/08/10. **선행:** 01~22의 코드 완료.
**Files:** 새 `docs/validation/windows-matrix.md`, `controller-matrix.md`, `performance.md`, `ui-checklist.md`; 측정 도구 `tools/AxisTune.Perf`는 배포 제외.
**Interfaces:** 최종 제품 코드 커밋 R·버전·workflow run·설치 EXE SHA-256을 고정한다. 이후 코드 변경이 생기면 R2를 만들고 영향을 받는 표와 최종 통합 검증을 다시 수행한다.

- [ ] Windows 지원 build별 깨끗한 VM에서 runtime 있음/없음, 드라이버 있음/없음, 관리자/표준 사용자, 신규/구버전 덮어쓰기/제거/재설치, 사용자 취소/재부팅/오프라인을 검사한다. 실제 installed exe로 시작 메뉴/검색/트레이/작업표시줄 아이콘, 중복 실행·자동 시작·정상/무응답 제거를 확인한다.
- [ ] 실제 PC에서 Xbox 360/Xbox USB·BT, PS4/PS5 USB·BT, Joy-Con 좌/우/페어, Switch Pro, generic raw 및 같은 모델 2대를 검사한다. 보유하지 않은 조합은 NotTested다. 다른 리매퍼/Steam Input·외부 가상 슬롯 경쟁도 포함한다.
- [ ] 원본/가상 입력을 XInput·DirectInput·SDL·Raw Input별로 기록한다. 목록 등록과 실제 게임 차단, 슬롯 표시와 게임 우선 선택을 구분한다. Off/종료/분리/복구 후 다른 앱의 HidHide 설정을 비교한다.
- [ ] 최소 창·100/125/150/200% DPI·한/영·다중 모니터에서 전체 매핑/튜닝 스크롤, 문자 잘림/겹침, D-pad 대칭·SVG 비율·클릭 강조/스크롤, 커브 marker/숫자를 확인한다.
- [ ] 동일 PC/전원/드라이버 조건에서 warm-up 뒤 Core와 엔진의 0 B, 입력 read→process→Submit 반환 및 tick p50/p95/p99, CPU·메모리·핸들을 5회 비교한다. 기준 대비 10% 이상 악화되면 원인을 설명·수정한다. 게임 화면까지 전체 1ms라고 부르지 않는다.
- [ ] idle/출력/프리뷰/드래그/진동/반복 핫플러그를 비교하고 8시간 연속 실행에서 지속 증가·고착·정리 실패를 검사한다. 실제 최초/재실행 시간을 기록한다.
- [ ] 두 publish·전체 테스트·Inno·서명은 같은 R에서 확인한다. 실패는 담당 Task 수정 커밋으로 돌아가고 실기 증거를 갱신한다. **Commit:** `test: record Windows installation controller and performance validation`.

## Task 24: 전체 재검토와 감사 항목 종결

**대응:** F01~F25, G01~G11 전체. **선행:** 23.
**Files:** 수정 추적표; 새 `docs/validation/remediation-closure.md`, 최종 배포 체크리스트.
**Interfaces:** 각 항목은 수정 커밋·실행 근거·실기 여부를 가져야 Closed가 된다. 아직 재현하지 못한 조건부 위험은 검증 결과와 잔여 조건을 명시하고 확정 결함과 구분한다.

- [ ] 초기 보고서와 수정 branch 전체를 다시 검토한다. 독립 리뷰가 가능하면 범위가 명확한 검토를 요청한다. 도구 실패 시 리뷰 미완료를 그대로 기록하고 직접 검토 결과로 대체했다고 명시한다.
- [ ] 25개 항목과 11개 보조 위험에 빠진 담당·검증·실패 처리가 없는지 확인한다. 새 P1/P2가 나오면 별도 수정 커밋과 관련 검증을 완료한 뒤 닫는다.
- [ ] 최종 제품 코드 R와 후속 증거 문서 커밋을 구분한다. 문서만 추가한 HEAD를 실제 빌드한 R인 것처럼 기록하지 않는다. 공개 배포 대상은 기록한 R/버전/해시와 일치해야 한다.
- [ ] P1 미해결 0, 확정 P2 해결/검증 완료, 지원표·서명·설치·성능 요건이 충족되면 배포 후보로 판정한다. 인증서·VM·장치 부족은 Blocked/HardwarePending으로 남겨 일반 배포를 보류한다.
- [ ] V-DOC, 깨끗한 상태와 전체 commit 목록 확인. **Commit:** `docs: close audit findings with verified remediation evidence`.

## 감사 항목 대응표

| 감사 ID | 내용 | 구현 Task | 최종 검증 |
|---|---|---|---|
| F01 | 미검증 관리자 설치 실행 | 05, 06 | 21~24 |
| F02 | 임시 파일 교체 창 | 05, 06 | 21, 23, 24 |
| F03 | 이름 기반 강제 종료 | 02, 13, 15 | 21, 23, 24 |
| F04 | 공유 HidHide 활성 상태 해제 | 03 | 23, 24 |
| F05 | 복원 정보 손실/whitelist 잔류 | 03, 15 | 23, 24 |
| F06 | 무조건 부모 장치 숨김 | 04 | 23, 24 |
| F07 | 숨김 실패 시 출력/오표시 | 04 | 23, 24 |
| F08 | 엔진 예외/초기화 수명 | 02 | 23, 24 |
| F09 | Join 시간 초과/조기 폐기 | 02, 15 | 23, 24 |
| F10 | 장치 없음 On 후 출력 미연결 | 02 | 23, 24 |
| F11 | raw→auto 핸들 잔류 | 07 | 23, 24 |
| F12 | 실제 Xbox 360 오필터 | 07 | 23, 24 |
| F13 | 핫플러그/잘못된 재선택 | 08 | 23, 24 |
| F14 | Off 후 진동 고착 | 08 | 23, 24 |
| F15 | null 프로파일 시작 실패 | 10 | 23, 24 |
| F16 | 원자 저장/종료 flush 부족 | 12 | 23, 24 |
| F17 | 오래된 캡처 적용 | 09 | 23, 24 |
| F18 | 역전 범위/겹친 데드존 | 11 | 23, 24 |
| F19 | 설치 완료/취소/동시성 | 06 | 23, 24 |
| F20 | 시작 등록/계정/제거 잔류 | 14, 15, 21 | 23, 24 |
| F21 | workflow 입력 스크립트 삽입 | 16 | 24 |
| F22 | 밀집 커브 드래그 예외 | 11 | 23, 24 |
| F23 | 업데이트 실패/버전 오표시 | 17 | 23, 24 |
| F24 | 실제 출력과 marker 불일치 | 18 | 23, 24 |
| F25 | UI LUT 재생성/중복 구독 | 19 | 23, 24 |

## 보조 위험 대응표

| ID | 감사 보고서 보조 항목 | 처리 Task와 종결 근거 |
|---|---|---|
| G01 | ViGEm EOL/updater/native 보안 | 05, 22, 23: 실제 버전/해시/서명/공지와 호환성 기록 |
| G02 | README XInput 단정 | 04, 22, 23: 지원 API/장치별 실제 결과로 설명 수정 |
| G03 | framework-dependent 런타임 누락 | 16, 23: runtime 없는 VM에서 감지/중단 또는 설치 흐름 확인 |
| G04 | 앱/설치/제거기 코드 서명 | 22, 23: signer/timestamp/체인과 artifact hash 확인 |
| G05 | IPC 이름 선점/ACL | 03, 13, 15, 21: 신뢰된 등록과 실제 peer/process/ACL 검증 |
| G06 | ShellExecute URL 범위 | 17: scheme/host/repo allowlist 거부 테스트 |
| G07 | 넓은 elevated UI 경계 | 21: 최소권한 실증·필요한 분리 적용; 미완료를 해결로 간주하지 않음 |
| G08 | NaN/generic rest=0 트리거 | 10, 11, 20, 23: finite neutral/명시 보정/실제 장치 확인 |
| G09 | seqlock 메모리 순서 | 20, 23: 장벽 근거·상관 필드 stress·할당/지연 결과 |
| G10 | 실기/시각/성능 검증 공백 | 23: 실제 지원표와 실패/NotTested 표시 |
| G11 | 독립 검토 도구 미완료 | 24: 실제 검토 결과 또는 도구 제한 및 직접 검토 범위 공개 |

## 착수·완료 체크

- [ ] 이 계획의 작업 경계와 커밋 규칙을 기준으로 구현을 시작한다. 현재 문서의 체크박스는 모두 미완료이며 이전 브랜치 커밋만으로 자동 완료하지 않는다.
- [ ] 각 Task에서 필요한 인터페이스·상태·경로가 다음 Task와 일치하는지 확인한다. 정책 변경은 이유·영향·새 검증을 기록한다.
- [ ] 구현/테스트/문서와 관계없는 개인 파일·빌드 출력·서명 자격 증명은 커밋하지 않는다.
- [ ] 마지막 결과에는 Task별 commit SHA, 자동 검사 결과, 실기 결과, 남은 Blocked 항목과 배포 판단을 함께 제공한다.
