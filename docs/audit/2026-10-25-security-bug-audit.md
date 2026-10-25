# AxisTune 보안·잠재 버그 조사

조사일: 2026-10-25 (Asia/Seoul)

검토 대상은 `53b98b85356abbdf481850a995627bbf66c3982f`의 전체 소스다. 현재 워크트리에는 이전 `codex/release-readiness` 브랜치에서 만든 안정화 변경이 포함되어 있지 않다. 따라서 이 보고서의 발견 사항을 그 변경까지 검토한 결과로 해석하면 안 된다. 제품 코드는 수정하지 않았다.

## 판단과 근거 수준

현재 소스는 일반 배포 전에 수정이 필요하다. 특히 관리자 권한으로 설치 파일을 실행하는 신뢰 경계, 공유 HidHide 설정의 소유권, 제거 시 종료 대상, 엔진 실패·종료 처리가 배포 차단 항목이다.

총 25개 항목을 정리했다: **P1 8개, P2 14개, P3 3개**. P1은 다음 배포 전에 해결할 높은 영향의 문제이고, P2는 주요 기능·데이터 안정성 문제, P3는 표시·성능 개선이다. 실제 침해가 발생했다는 뜻은 아니다. 네트워크 응답 변조, 로컬 파일 바꿔치기, 장치별 숨김 영향은 각각 필요한 전제와 미검증 범위를 따로 적었다. 원격 비인증 공격자가 바로 악용할 수 있는 P0 취약점은 이번 조사에서 확인하지 못했다.

- **실행 확인:** Release 솔루션 빌드 경고 0·오류 0, 기존 Core 테스트 31/31 통과.
- **의존성 조회:** NuGet 직접·전이 패키지 취약점 조회 성공, 알려진 취약 패키지 항목은 반환되지 않았다. 설치된 커널 드라이버와 모든 native 바이너리의 취약점 부재를 뜻하지 않는다.
- **게시 확인:** win-x64 framework-dependent publish 성공. 생성된 runtimeconfig는 `Microsoft.NETCore.App 10.0.0`을 요구하며 SDL3.dll이 포함되어 있다. 실제 설치 실행은 하지 않았다.
- **격리 프로브:** 실제 사용자 설정을 건드리지 않고 메모리 안의 잘못된 프로파일과 Core 처리를 검사했다. null 구조 3종에서 NullReferenceException, 잘못된 커브 드래그 구간에서 ArgumentException을 확인했다.
- **성능 프로브:** warm-up 뒤 `ProcessingProfile.Apply` 1,000,000회 관리 힙 할당 0 B. 엔진 전체, native 드라이버 지연, UI 프레임 성능을 측정한 결과는 아니다.
- **CI 확인:** version 문자열이 별도 PowerShell 명령으로 파싱될 수 있음을 AST 파싱으로 확인했다. 삽입된 명령은 실행하지 않았다.
- **서명 확인:** 이번에 빌드한 AxisTune.exe는 `NotSigned`다. Inno 컴파일러는 설치되어 있지 않아 설치 EXE는 만들지 못했다.

## 01 — P1: 드라이버 설치 파일을 검증 없이 관리자 권한으로 실행

근거: [DriverInstaller.cs:59](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/DriverInstaller.cs:59), [DriverInstaller.cs:88](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/DriverInstaller.cs:88), [app.manifest:12](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/app.manifest:12).

- **조건/원인:** latest 응답에서 처음 발견한 EXE 또는 MSI를 선택한다. 버전·정확한 자산명·아키텍처·게시자·Authenticode 체인·별도 고정 SHA-256을 확인하지 않는다.
- **영향:** 공급망 또는 다운로드 경로가 침해되거나 잘못된 자산이 게시되면, 앱이 받은 바이너리를 관리자 권한으로 실행할 수 있다. 정상 GitHub HTTPS 응답이 현재 변조되었다는 증거는 없으며, 네트워크 공격을 재현한 것은 아니다.
- **수정:** 검토된 버전·자산·지원 아키텍처를 고정하고, 실행 직전 WinVerifyTrust와 승인 게시자 및 독립된 기대 해시를 모두 확인한다. 검증 실패는 실행을 막아야 한다.
- **검증:** 해시 불일치·미서명·다른 게시자·잘못된 아키텍처·임의 호스트·복수 자산 사례가 실행 함수에 도달하지 않는지 확인한다.

## 02 — P1: 예측 가능한 임시 경로에서 파일 교체 창이 존재

근거: [DriverInstaller.cs:66](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/DriverInstaller.cs:66).

- **조건/원인:** `%TEMP%\AxisTune\<릴리스 파일명>`에 덮어쓴 후 파일 핸들을 닫고, 경로를 다시 열어 실행한다. 경로가 고정되어 있고 검증·실행 사이 파일을 보호하는 핸들도 없다.
- **영향:** 해당 임시 경로에 쓸 수 있는 로컬 프로세스가 파일을 바꿀 수 있는 경쟁 구간이 생긴다. 실제 권한 상승 악용 가능성은 그 PC의 ACL·무결성 레이블·계정 구성에 의존하며, 이번 조사에서는 ACL 공격이나 권한 상승을 실행하지 않았다.
- **수정:** 설치별 임의 전용 디렉터리, CreateNew, 경로 범위 검사, 쓰기/삭제 공유를 허용하지 않는 핸들, 실행 직전 검증을 사용한다. 설치 프로세스가 끝난 후 정리한다.
- **검증:** 검증부터 실행 완료 사이 다른 쓰기/교체 시도가 실패하는지 별도 테스트 사용자 환경에서 검사한다.

## 03 — P1: 제거·업데이트가 같은 이름의 다른 프로그램까지 강제 종료

근거: [AxisTune.iss:71](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/installer/AxisTune.iss:71), [AxisTune.iss:79](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/installer/AxisTune.iss:79).

- **조건/원인:** 정상 종료 신호 후 3초를 자고 `taskkill /F /IM AxisTune.exe /T`를 실행한다. 실행 경로·PID 시작 시각·세션을 확인하지 않고 종료 결과 코드도 사용하지 않는다. 이후 설치·제거는 항상 진행 가능한 것으로 반환한다.
- **영향:** 다른 경로의 개발 빌드·별도 설치·동일 이름 프로그램과 자식 프로세스가 종료될 수 있다. 반대로 실제 설치 인스턴스 종료가 실패해도 성공으로 진행해 파일이 남을 수 있다. 강제 종료에서는 HidHide 복원이 실행되지 않는다.
- **수정:** 설치 경로와 일치하는 PID·시작 시각·세션을 OS에서 확인하고 정상 종료를 bounded wait로 기다린다. 강제 종료 직전 동일성을 재검증하고, 종료 및 HidHide 복구가 실패하면 제거를 중단하거나 재시작 필요를 알린다.
- **검증:** 다른 경로·재사용 PID·다른 세션·권한 거부·무응답 UI·복구 실패를 포함한다.

## 04 — P1: 앱이 변경하지 않은 HidHide 전역 활성 상태까지 해제

근거: [HidHideController.cs:58](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/HidHide/HidHideController.cs:58), [TuningEngine.cs:314](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:314).

- **조건/원인:** Restore는 앱 소유 숨김 항목이 없어도 `_service.IsActive = false`를 실행한다. 활성화 전 상태와 기존 목록을 저장하지 않는다.
- **영향:** 다른 리매퍼가 사용 중인 HidHide를 AxisTune의 On/Off·장치 변경·종료가 꺼버릴 수 있다. 장치를 선택하지 않고 앱을 종료하는 경로도 Restore에 도달한다.
- **수정:** 기존 활성 상태와 목록을 보존하고 앱이 실제 추가한 변경만 복원한다. 외부 변경이 있거나 소유권이 불확실하면 전역 상태를 덮어쓰지 않는다.
- **검증:** 다른 앱의 숨김이 이미 활성인 상태에서 AxisTune를 실행·Off·종료해 설정이 유지되는지 비교한다. [HidHide 공식 지침](https://docs.nefarius.at/projects/HidHide/CLI-Usage/)도 기존 사용자 목록 보존을 요구한다.

## 05 — P1: HidHide 복원 실패·비정상 종료의 복구 정보가 사라짐

근거: [HidHideController.cs:42](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/HidHide/HidHideController.cs:42), [HidHideController.cs:64](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/HidHide/HidHideController.cs:64).

- **조건/원인:** 삭제 실패를 무시하고 finally에서 `_hidden.Clear()`를 실행한다. 소유 목록은 메모리에만 있고 whitelist 추가에는 대응 제거가 없다.
- **영향:** 실패한 숨김 항목을 재시도할 근거가 없어진다. 충돌·강제 종료 뒤 숨김이나 허용 경로가 남을 수 있으며, 제거 프로그램에도 복구 진입점이 없다.
- **수정:** 변경 의도를 먼저 원자적으로 영구 저장하고 성공한 변경만 소유 처리한다. 실패 항목을 기록에 유지해 다음 시작과 `--recover-hidhide` 같은 별도 복구 경로에서 재시도한다. 기존 사용자 whitelist 항목은 보존한다.
- **검증:** 부분 실패·재시작·반복 복원·강제 종료 후 별도 복구를 확인한다.

## 06 — P2: 컨트롤러 종류 확인 없이 부모 장치까지 숨김

근거: [DeviceLocator.cs:28](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/HidHide/DeviceLocator.cs:28).

- **조건/원인:** 선택 인터페이스의 부모 노드를 무조건 숨김 대상에 추가한다. HID/XInput/USB 복합 장치·BT 공유 어댑터의 경계를 구분하지 않는다.
- **영향:** 장치 트리에 따라 선택 컨트롤러 외 복합 기능이나 공유 노드까지 영향을 받을 수 있다. 실제 어느 기능이 사라지는지는 하드웨어별 실기가 필요하다.
- **수정:** DirectInput은 정확한 HID 노드만, XInput은 같은 장치의 확인된 base container·XUSB 노드만 선택한다. 임의 부모를 추가하지 않는다.
- **검증:** 키보드/오디오 등 복합 기능과 공유 BT 노드가 제외되는 fixture 및 실제 장치 검증이 필요하다. [공식 CLI 문서](https://docs.nefarius.at/projects/HidHide/CLI-Usage/)도 일반 HID의 임의 USB 부모 숨김을 경고한다.

## 07 — P1: 원본 숨김 실패에도 가상 출력이 켜지고 숨김 표시가 틀릴 수 있음

근거: [TuningEngine.cs:283](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:283), [TuningEngine.cs:321](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:321), [HidHideController.cs:27](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/HidHide/HidHideController.cs:27).

- **조건/원인:** 가상 패드를 먼저 연결하고 숨김 예외는 무시한다. IsHiding은 실제 활성 상태가 아닌 `_hidden.Count`만 본다. 항목 추가 뒤 활성화가 실패해도 true가 될 수 있다.
- **영향:** 게임에 원본과 정제 입력이 동시에 전달된다. 목록 등록을 실제 외부 앱 접근 차단으로 오인할 수 있어 제품의 핵심 보장이 깨진다.
- **수정:** 숨김 결과를 Unsupported/Failed/Configured로 구분하고 기본적으로 실패 시 가상 출력을 막는다. 중복 입력 허용은 명시적 선택으로 제공한다. Configured와 실제 게임 검증을 구분한다.
- **검증:** 숨김 활성화 실패·부분 추가·HidHide 미설치·외부 XInput/DirectInput 접근을 각각 확인한다.

## 08 — P1: 엔진 초기화·읽기·제출 예외가 앱 종료로 전파

근거: [TuningEngine.cs:188](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:188), [TuningEngine.cs:249](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:249), [VirtualXboxController.cs:30](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Output/ViGem/VirtualXboxController.cs:30).

- **조건/원인:** SDL 초기화는 try/finally 밖에 있고 실패 반환 시 `_running`을 해제하지 않는다. 메인 루프에는 finally만 있어 읽기·Submit의 예외를 복구하지 않는다. ViGEm Connect 중간 실패도 생성한 client/pad를 트랜잭션으로 정리하지 않는다.
- **영향:** native DLL 문제나 드라이버 장애가 백그라운드 스레드의 처리되지 않은 예외로 앱 종료를 유발할 수 있다. 초기화 실패 뒤에는 이미 실행 중으로 남아 Start 재시도도 막힌다.
- **수정:** 초기화부터 전체 수명을 예외 경계로 감싸고 실제 스레드 생존과 요청 상태를 분리한다. neutral 제출·진동 중단·출력 해제·숨김 복원을 독립적으로 시도하며 실패 상태를 알린다. 연결 실패 자원도 즉시 정리한다.
- **검증:** DLL/초기화 실패, 읽기/제출 예외, 연결 중간 실패 후 재시도를 장애 주입으로 검증한다.

## 09 — P1: 엔진 종료 시간 초과를 성공 처리하고 대기 핸들을 폐기

근거: [TuningEngine.cs:98](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:98), [TuningEngine.cs:459](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:459), [App.axaml.cs:219](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/App.axaml.cs:219).

- **조건/원인:** Join(2000)의 반환값을 무시하고 `_thread = null`로 만든다. Dispose는 살아 있는 엔진/피드백 콜백이 사용할 수 있는 `_wake`를 폐기한다.
- **영향:** 정리 완료 전 앱이 종료되어 숨김이 남거나, 종료 중 ObjectDisposedException이 생길 수 있다. 실제 엔진 종료 실패를 설치 프로그램이 구분할 수 없다.
- **수정:** 스레드가 살아 있으면 핸들을 보존하고 명시적 시간 초과를 반환한다. 정리 완료를 확인한 뒤 UI 종료와 자원 폐기를 진행한다.
- **검증:** Read/Submit을 지연시켜 Join 시간 초과·늦은 피드백·재시도 경로를 확인한다.

## 10 — P2: 장치 없는 상태에서 On 후 선택하면 가상 출력 미연결

근거: [TuningEngine.cs:112](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:112), [TuningEngine.cs:272](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:272), [TuningEngine.cs:439](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:439).

- **조건:** 장치 없이 On → 나중에 물리 장치 선택.
- **원인/영향:** 첫 On은 `_enabled=true`만 설정한다. 선택 경로는 ReapplyHide만 호출해 Connect를 실행하지 않는다. 표시 상태는 IsConnected를 확인하지 않아 Active가 되지만 실제 출력 조건은 false다.
- **수정/검증:** On 의도와 실제 출력 연결을 분리한 공통 상태 조정 경로를 사용하고 이 순서를 회귀 테스트한다.

## 11 — P2: 수동 매핑에서 자동 매핑으로 전환해도 raw 핸들이 남음

근거: [SdlGamepadService.cs:113](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Input/Sdl/SdlGamepadService.cs:113), [TuningEngine.cs:232](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:232).

- **조건:** SDL gamepad로 인식되는 장치에서 수동 매핑을 켰다가 끄거나 raw 장치에서 자동 장치로 변경.
- **원인/영향:** OpenGamepad는 CloseJoystick를 부르지 않는다. 두 핸들이 존재하면 엔진은 HasOpenJoystick를 우선하므로 자동 입력 대신 이전 raw 입력에 Empty 매핑을 적용할 수 있다.
- **수정/검증:** 모드/장치 전환 전 기존 두 핸들을 모두 닫고 단 하나의 입력 모드만 활성화되는지 검사한다.

## 12 — P2: 실제 Xbox 360 유선 패드를 가상 패드로 제거

근거: [DetectedGamepad.cs:16](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Input/Sdl/DetectedGamepad.cs:16), [SdlGamepadService.cs:105](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Input/Sdl/SdlGamepadService.cs:105).

- **조건/영향:** VID/PID 045E:028E인 실제 Xbox 360과 호환 장치가 입력 목록에서 사라진다. 이 ID는 가상 패드 전용이 아니다. [SDL 공식 장치 목록](https://github.com/libsdl-org/SDL/blob/main/src/joystick/controller_list.h)도 Microsoft Xbox 360 Wired Controller로 등록한다.
- **수정/검증:** 가상 버스 ancestry·소유한 가상 장치 identity 등으로 구분하고, 실제 같은 VID/PID 장치를 유지하는 테스트를 추가한다.

## 13 — P2: 핫플러그 수명 처리와 안정된 재선택 식별자가 없음

근거: [SdlGamepadService.cs:79](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Input/Sdl/SdlGamepadService.cs:79), [MainViewModel.cs:378](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:378).

- **조건/원인:** 연결·분리 이벤트를 소비해 목록/엔진 상태를 조정하는 코드가 없다. 선택 복원은 영구 식별자가 아닌 SDL instance ID를 저장하고, 일치하지 않으면 첫 장치를 선택한다.
- **영향:** 재연결 자동 복원과 분리 시 출력/숨김 정리가 보장되지 않는다. 다른 순서로 연결된 복수 장치에서 의도하지 않은 장치를 선택할 수 있다. 분리 시 실제 마지막 보고 값의 거동은 SDL·장치별 실기가 필요하다.
- **수정/검증:** 엔진 스레드에서 핫플러그를 처리하고 serial/path identity를 사용한다. 모호한 동일 모델은 추측하지 않는다. USB/BT·동일 모델 2대·Joy-Con 분리·재연결을 검사한다.

## 14 — P2: 드라이버 Off가 지속 중인 물리 진동을 멈추지 않음

근거: [SdlGamepadService.cs:189](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Input/Sdl/SdlGamepadService.cs:189), [TuningEngine.cs:299](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/TuningEngine.cs:299).

- **조건/원인:** 기본 진동 기간은 0xFFFFFFFFms이며 Off는 SDL 장치를 유지한 채 가상 패드만 분리한다. 0 진동 전송과 대기 중 진동 명령 초기화가 없다.
- **영향:** 게임이 진동 중일 때 Off하면 장치가 계속 진동할 수 있다. 이미 대기 중인 nonzero 명령이 Off 이후 전달될 수도 있다. 하드웨어의 자체 기간 제한에 따라 실제 지속 시간은 다르다.
- **수정/검증:** Off·장치 교체·오류 전에 0/0 진동을 전송하고 pending feedback을 비운다. [SDL 문서](https://wiki.libsdl.org/SDL3/SDL_RumbleGamepad)는 0 강도 호출로 진동을 중단한다고 명시한다.

## 15 — P2: 문법상 정상인 손상 프로파일이 앱 시작을 반복 실패시킴

근거: [ProfileDocumentStore.cs:23](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/ProfileDocumentStore.cs:23), [MainViewModel.cs:150](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:150), [ProfileSerializer.cs:19](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Core/Profiles/ProfileSerializer.cs:19).

- **재현 확인:** `Profiles: [null]`, 축의 `Curve: null`, `Points: [null, ...]`은 JSON 역직렬화에 성공한 뒤 사용 경로에서 NullReferenceException을 발생시킨다. 실제 사용자 파일 대신 격리된 DTO에서 세 경로를 확인했다.
- **영향:** Load의 catch 밖에서 예외가 발생해 기본 프로파일로 복구되지 않는다. 사용자가 파일을 수정/제거할 때까지 앱 시작이 실패할 수 있다.
- **수정/검증:** DTO 전체 구조, 항목 null, enum·채널·목록 크기·유한 숫자를 경계에서 검증한다. 원본을 백업/격리한 뒤 안전한 기본값으로 시작하고 원인을 알린다.

## 16 — P2: 저장 원자성·실패 알림·종료 전 flush 부족으로 설정 손실

근거: [ProfileDocumentStore.cs:33](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/ProfileDocumentStore.cs:33), [SettingsStore.cs:32](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/SettingsStore.cs:32), [MainViewModel.cs:295](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:295), [App.axaml.cs:207](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/App.axaml.cs:207).

- **조건/원인:** 저장은 기존 파일을 직접 덮어쓰며 실패를 숨긴다. 프로파일은 400ms 디바운스되지만 완전 종료 경로는 대기 중 저장을 flush하지 않는다.
- **영향:** 쓰기 중 비정상 종료로 파일이 손상되거나, 수정 직후 400ms 안에 트레이 Exit/프로세스 종료 시 마지막 편집이 사라질 수 있다. X로 트레이에 숨기는 동작만으로는 이 디바운스 손실이 발생한다고 단정하지 않는다.
- **수정/검증:** 임시 파일 flush→원자 교체와 백업, 실패 상태 표시, 정상 완전 종료 전 동기화된 flush를 추가한다. 저장 중 장애와 수정 직후 Exit를 검사한다.

## 17 — P2: 이전 바인딩 캡처 콜백이 새 프로파일/모드를 덮어쓸 수 있음

근거: [MappingViewModel.cs:109](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MappingViewModel.cs:109), [MappingViewModel.cs:186](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MappingViewModel.cs:186), [MainViewModel.cs:158](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:158).

- **조건:** 바인딩 대기 중 프로파일을 전환하거나 수동 매핑을 끈 뒤 물리 입력을 발생시킨다.
- **원인/영향:** 전환은 기존 캡처를 취소하지 않는다. 이전 VM의 OnCaptured가 RaiseChanged에서 직접 RequestSetMapping을 보내 새 활성 매핑을 덮어쓸 수 있다. 빠르게 다른 행을 바인딩할 때 이전 취소 콜백이 새 캡처 UI 상태를 지우는 경로도 있다.
- **수정/검증:** 프로파일/장치/모드 전환에서 캡처를 취소하고 generation 또는 session token으로 오래된 콜백을 무시한다. 엔진 적용은 현재 활성 VM/모드만 수행하게 한다.

## 18 — P2: 정상 UI에서 역전된 입력 범위·겹친 데드존을 만들 수 있음

근거: [MainWindow.axaml:199](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/MainWindow.axaml:199), [AxisConfig.cs:45](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.Core/Axis/AxisConfig.cs:45).

- **조건/원인:** min/max와 inner/outer 슬라이더는 각각 제한만 있고 `min < max`, `inner + outer < 1` 관계 검증이 없다. Core도 잘못된 span에 역수 0을 넣어 수용한다.
- **영향:** 예를 들어 min 0.8/max 0.2는 부드러운 보정 대신 임계점에서 0→최대 출력으로 뛰는 설정이 된다. 이는 0으로 나누는 예외가 아니라 잘못된 출력 의미 문제다.
- **수정/검증:** UI에서 관계를 유지하고 Core에서도 일관되게 거부/정규화한다. 경계·동일·역전·겹침 조합을 검사한다.

## 19 — P2: 드라이버 설치 완료를 기다리지 않고 UI를 다시 활성화

근거: [DriverInstaller.cs:103](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/DriverInstaller.cs:103), [DriverStatusViewModel.cs:55](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/DriverStatusViewModel.cs:55).

- **조건/원인:** Process.Start 직후 true를 반환하고 UI는 IsBusy=false로 재탐지한다. 설치 종료 코드·사용자 취소·재부팅 필요를 받지 못하며 두 드라이버 VM의 설치 잠금도 서로 독립이다. 취소 토큰은 항상 None이고 다운로드는 전체 byte 배열이다.
- **영향:** 설치 중 반복/동시 설치가 가능하고 취소나 실패를 정확히 표시할 수 없다. 크기 제한이 없어 예상 밖 대용량 자산을 메모리에 적재할 수 있다.
- **수정/검증:** 전역 설치 gate, 스트리밍·크기 상한·다운로드 취소, 비동기 프로세스 대기와 공식 종료 코드 매핑을 사용한다. 실행된 설치기는 임의로 강제 종료하지 않는다.

## 20 — P2: 관리자 실행 앱의 자동 시작과 계정·등록 결과가 맞지 않음

근거: [StartupManager.cs:27](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/StartupManager.cs:27), [MainViewModel.cs:515](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:515), [app.manifest:12](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/app.manifest:12).

- **조건/원인:** requireAdministrator 앱을 HKCU Run에 넣는 것만으로 로그인 시 필요한 권한 상승을 해결하지 못한다. IsEnabled는 값이 존재하는지만 확인하고, setter는 성공 결과를 반환하지 않는다. 다른 관리자 자격 증명을 사용하면 HKCU/AppData도 그 계정 범위가 된다. 제거 시 Run 값 삭제도 없다.
- **영향:** 설정은 켜졌지만 로그인 실행이 실패하거나 의도한 사용자와 다른 계정에 등록될 수 있다. 등록 예외가 UI까지 전파되며 제거 후 깨진 시작 항목이 남는다. 실제 Windows 로그인 결과는 이번 조사에서 실행하지 않았다.
- **수정/검증:** 현재 사용자 SID·보호 설치 경로·대화형 세션을 확인하는 예약 작업 또는 별도 권한 broker를 설계하고 성공 결과만 저장한다. 다른 자격 증명 사용을 구분한다. 관리자/표준 사용자·업데이트·제거 후 실제 로그인을 검사한다.
- **참고:** [Microsoft의 권한 상승/사용자별 경로 설명](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/user-account-control-for-game-developers), [Run 등록 동작](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys).

## 21 — P2: GitHub Actions version 입력을 PowerShell 코드에 직접 삽입

근거: [build-installer.yml:42](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/.github/workflows/build-installer.yml:42), [build-installer.yml:49](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/.github/workflows/build-installer.yml:49).

- **확인:** version 문자열에 PowerShell 구문이 들어가면 추가 명령 AST가 생성되는 것을 실행 없이 확인했다. 단순 빌드 인자 값으로만 취급되지 않는다.
- **공격 전제/영향:** workflow_dispatch 권한 또는 그 입력 경로의 제어가 필요하다. 익명 외부 사용자가 바로 실행할 수 있는 취약점으로 분류하지 않는다. 영향은 job에 부여된 토큰·시크릿 권한과 artifact 신뢰 범위에 달려 있다. permissions도 명시되어 있지 않다.
- **수정/검증:** 입력을 환경 변수로 전달해 엄격한 버전 형식/길이를 검사하고 인자 데이터로 넘긴다. 최소 token 권한과 checkout 자격 증명 정책을 고정한다. [GitHub 공식 권고](https://docs.github.com/en/actions/reference/security/secure-use)와 일치하는 방식이다.

## 22 — P2: 너무 가까운 커브 제어점에서 드래그가 예외를 발생

근거: [CurveEditor.cs:180](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Controls/CurveEditor.cs:180), [CurveEditor.cs:207](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Controls/CurveEditor.cs:207).

- **조건/원인:** 이웃 X 간격이 0.002보다 작으면 `left = 이전 X + 0.001`, `right = 다음 X - 0.001`에서 left > right가 된다. 추가/로드 시 해당 간격 불변식을 강제하지 않는다.
- **영향/근거 수준:** 이 상태의 내부 점을 드래그하면 Math.Clamp가 ArgumentException을 던진다. 역전된 구간의 수학 호출은 격리 프로브에서 재현했고, 실제 포인터 조작은 하지 않았다. 가까운 점을 담은 외부 프로파일은 입력 경로가 된다.
- **수정/검증:** 삽입/로드 때 최소 간격을 정규화하고, 드래그에서도 빈 구간을 안전 처리한다. 동일 X·밀집 제어점·작은 창을 검사한다.

## 23 — P3: 업데이트 오류와 잘못된 태그를 사용자가 구분할 수 없음

근거: [UpdateChecker.cs:55](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/UpdateChecker.cs:55), [UpdateChecker.cs:71](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Services/UpdateChecker.cs:71), [MainViewModel.cs:349](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:349).

- **조건/영향:** 404·403/429·오프라인·timeout·취소가 모두 null이 되어 수동 확인 뒤 문구가 비어 버린다. 별도로 파싱 불가능한 tag는 IsNewer=false인 UpdateInfo가 되어 '최신 버전'으로 표시될 수 있다. 네트워크 실패 자체가 '최신'으로 표시된다는 뜻은 아니다.
- **수정/검증:** 성공/새 릴리스 없음/제한/오류/취소/잘못된 버전을 구분하는 결과와 SemVer 정책을 제공한다. 현재 버전의 prerelease 표기도 보존해 비교한다.

## 24 — P3: 커브의 녹색 미리보기 점이 실제 정제 출력과 불일치

근거: [CurveEditor.cs:295](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Controls/CurveEditor.cs:295), [MainWindow.axaml:176](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/MainWindow.axaml:176), [MainViewModel.cs:438](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/MainViewModel.cs:438).

- **원인/조건:** 숫자 출력은 엔진 processed 값을 쓰지만 녹색 점은 raw 크기에 LUT만 적용한다. InputMin/Max·데드존·트리거 invert를 적용하지 않는다.
- **영향:** 예를 들어 min=0.2, raw=0.2인 선형 축은 실제 출력 0이지만 녹색 점은 y=0.2 위치다. 사용자가 그래프를 실제 출력 표시로 해석하면 튜닝 결과를 오판한다.
- **수정/검증:** 실제 PreviewOutput을 전달하거나 전체 AxisConfig 파이프라인과 같은 좌표 변환을 사용한다. 그래프가 순수 커브만 뜻한다면 마커/축 설명을 명확히 바꾼다.

## 25 — P3: 프리뷰 렌더링마다 LUT 재생성과 프리셋 이벤트 중복 연결

근거: [CurveEditor.cs:278](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Controls/CurveEditor.cs:278), [CurveEditor.cs:319](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/Controls/CurveEditor.cs:319), [AxisTuningViewModel.cs:108](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/AxisTuningViewModel.cs:108), [AxisTuningViewModel.cs:132](C:/Users/AHRI2nd/.codex/worktrees/release-readiness/AxisTune/AxisTune.App/ViewModels/AxisTuningViewModel.cs:132).

- **원인:** Render가 매번 제어점 배열·CurveDefinition·접선·LUT·geometry/brush를 생성한다. PreviewInput 변경은 AffectsRender이므로 곡선이 그대로여도 LUT를 다시 만든다. 프리셋은 명시적 PropertyChanged 구독 뒤 Points.Add의 CollectionChanged에서도 같은 구독을 추가한다.
- **영향:** 움직이는 프리뷰에서 UI GC 부하가 생기고, 프리셋 후 점 편집이 동일 엔진 LUT 재생성을 중복 요청한다. 실제 CPU/지연 악화 정도는 측정하지 않았다. Core Apply 자체는 이번 프로브에서 0 B였다.
- **수정/검증:** 제어점/보간 변경에만 LUT·geometry를 캐시 갱신하고 이벤트 구독을 한 경로로 통일한다. idle/프리뷰/드래그별 UI 할당과 엔진 틱 분포를 비교한다.

## 배포·문서 공백과 아직 확정하지 않은 위험

아래는 위 25개와 중복 집계하지 않았다.

1. **ViGEm 유지보수 종료:** [공식 EOL 문서](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)는 프로젝트와 client library의 종료 및 오래된 updater 도메인 위험을 설명한다. 현재 설치된 드라이버 버전은 검사하지 않았다. 의존성 패키지 조회 결과만으로 커널 드라이버의 안전을 보장하면 안 된다.
2. **README의 XInput 설명 오류:** README 72~76행은 XInput 숨김을 일괄 불가능으로 설명한다. 현재 [HidHide 공식 FAQ](https://docs.nefarius.at/projects/HidHide/FAQ/)는 HID 외 base-container/XUSB 처리와 장치 stack 재생성, Raw Input 한계를 구분한다. 실제 장치/드라이버 버전에서 확인한 지원표로 고쳐야 한다.
3. **런타임 미포함 설치 선택:** framework-dependent publish는 성공했지만 Inno에 런타임 존재 확인/설치 절차가 없다. `selfContained=false` 파일을 런타임 없는 PC에 배포하면 실행되지 않는다. 기본 self-contained 경로도 실제 깨끗한 VM에서는 아직 검사하지 않았다.
4. **코드 서명:** 로컬 앱 EXE는 미서명이고 workflow에 서명 단계가 없다. 배포 설치기/제거기 서명과 timestamp 정책, SmartScreen 실제 동작은 미검증이다. 코드 서명만으로 경고가 즉시 사라진다고 보장할 수는 없다.
5. **고정 IPC 이름:** Program 11~13/26/76~77행은 고정 named mutex/event의 기존 소유자와 앱 identity를 검증하지 않는다. 같은 세션에서 이름을 선점하면 오탐 중복 실행/시작 실패를 유발할 수 있다. 실제 DACL·무결성 수준별 허용과 공격 성공은 검증하지 않았으며 권한 상승 취약점으로 단정하지 않는다.
6. **ShellExecute 링크:** 업데이트 응답의 html_url을 scheme/저장소 범위 검사 없이 연다. 기본 API URL은 고정 GitHub HTTPS라 일반 release 작성자가 임의 URL scheme을 주입할 수 있다고 확인한 것은 아니다. 신뢰 응답 경계가 바뀌기 전에 HTTPS·공식 저장소 경로 제한을 두는 편이 좋다.
7. **관리자 프로세스의 넓은 범위:** UI·설정 파싱·네트워크·native 입력 모두 elevated 프로세스 안에 있다. 개별 입력 파싱 문제가 관리자 권한으로 이어질 수 있는 구조이므로 장기적으로 일반 권한 UI와 최소 기능 broker를 검토할 가치가 있다. 그 자체를 새로운 악용 취약점으로 집계하지 않았다.
8. **숫자·generic 매핑 한계:** raw 축의 rest=0을 트리거로 지정하면 현재 [-1,1]→[0,1] 변환 결과가 0.5다(프로브 확인). 장치가 rest=-32768이라는 가정이 맞지 않으면 추가 보정이 필요하다. Core의 NaN 입력도 유한 출력으로 강제되지 않는다. 정상 SDL 정규화 입력에서 NaN 발생은 확인하지 않았다.
9. **seqlock 메모리 모델:** preview의 Volatile 읽기/쓰기만으로 모든 재배치를 막는지 별도 검토/스트레스 검사가 필요하다. 현재 Windows x64에서 찢어진 스냅샷을 재현하지 않았으므로 확정 결함으로 집계하지 않았다.
10. **실기/시각 검증:** 드라이버 설치·재부팅·실제 XInput/DirectInput/Raw Input 차단·USB/BT/Joy-Con·Steam Input 공존·100/125/150/200% DPI와 최소 창 스크롤은 실행하지 않았다. 현재 앱의 종료 경로가 공유 HidHide 상태를 바꾸기 때문에 실제 사용 PC에서 무조건 앱을 켰다 끄는 것을 검증으로 대신하지 않았다.
11. **독립 리뷰 제한:** 한 보조 리뷰는 모델 용량 제한, 다른 리뷰는 도구의 보안 분류로 중단되어 독립 검토 결과를 얻지 못했다. 위 결론은 직접 소스 확인·공식 문서·로컬 검증에 근거한다.

## 검증 명령과 격리 프로브 결과

.NET SDK 10.0.303. 다음 명령은 현재 워크트리에서 실행했다.

```powershell
dotnet restore AxisTune.sln -m:1 -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet build AxisTune.sln -c Release --no-restore -m:1 --verbosity minimal
dotnet test AxisTune.sln -c Release --no-build --no-restore -m:1 --logger "console;verbosity=minimal"
dotnet list AxisTune.sln package --vulnerable --include-transitive --format json
dotnet publish AxisTune.App/AxisTune.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -o artifacts/audit-framework-dependent
```

실제 AppData 파일 대신 `artifacts/audit-probes`의 임시 .NET 콘솔에서 public Core DTO/처리 API와 동일한 로드 후 접근식을 호출했다. 이 디렉터리는 제품 솔루션이나 배포물에 추가하지 않았다.

```text
valid-json-null-curve: NullReferenceException
valid-json-null-profile-entry: NullReferenceException
valid-json-null-curve-point: NullReferenceException
core-nan-result-is-finite=False
core-nan-input: completed
close-curve-points-drag-bounds: ArgumentException
raw-axis-rest-zero-trigger=0.5
core-apply-1M-allocated-bytes=0
```

NaN 프로브의 completed는 예외 없이 반환했다는 뜻이며, 유한 출력 검증에 통과했다는 뜻은 아니다. Math.Clamp 프로브는 UI에서 산출하는 역전 구간의 예외를 확인한 것이며, 포인터 이벤트 자동화 성공으로 해석하면 안 된다.

CI version 삽입은 PowerShell Parser로만 검사했다. 생성 AST에 기존 dotnet 이외의 명령이 나타나고 문법 오류는 0개였다. CI 권한 탈취나 runner 명령 실행은 하지 않았다.

## 권장 수정 순서와 완료 기준

1. 01~09의 실행 신뢰 경계·종료 대상·HidHide 소유권·실패 정리를 우선 해결한다. 06은 실제 장치 영향은 조건부이지만 범위 제한을 함께 고치는 것이 맞다.
2. 10~18의 엔진 상태·핫플러그·모드/캡처·설정 복구를 실패 사례로 검증한다.
3. 19~22의 설치 수명·로그인 작업·workflow 입력·커브 구간 검증을 정리한다.
4. 23~25의 업데이트 안내·프리뷰 의미·UI 캐싱을 적용한다.
5. 같은 커밋에서 전체 테스트·양쪽 publish·Inno 컴파일을 수행하고, 깨끗한 Windows VM/실제 컨트롤러에서 설치·종료·숨김·복원과 성능을 검증한다.

Core 테스트 통과와 알려진 NuGet 취약점 없음은 위 시스템 통합 문제의 해결 증거를 대신하지 않는다. 일반 배포 판단은 높은 영향의 결함 해결과 실기 표가 갖춰진 뒤 다시 내려야 한다.
