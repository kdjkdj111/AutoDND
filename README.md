# AutoDND Controller

작업 맥락 기반 Windows 11 방해금지(DND) 상태 자동 제어기입니다.
사용자가 집중 작업 창(IDE, 문서 도구, 개발 관련 브라우저 탭 등)에 일정 시간 이상 머무르면 비간섭 플로팅 오버레이로 방해금지 켜기를 제안하고, Windows 11 `IQuietHoursSettings` COM 인터페이스를 통해 실제 OS 방해금지 상태를 전환합니다.

![AutoDND Real-time Monitor](docs/04_implementation_testing/screenshots/main_monitor.png)

## 주요 기능

- **실시간 작업 맥락 판별**: 프로세스 기반 1차 규칙과 로컬 ONNX(`multilingual-e5-small` + zero-alloc Unigram Viterbi 토크나이저) 2차 의미 추론 결합
- **비간섭 상태 전이 머신**: `Idle` / `Exploring` / `FocusedActive` / `Paused` / `CooldownLocked` 상태 기반 오작동 방지 및 재제안 쿨다운 제어
- **Windows 11 네이티브 연동**: `user32` 활성 창·유휴 입력 감시, `shell32` 전체화면 감지, `IQuietHoursSettings` COM 기반 실제 OS 방해금지 제어
- **비간섭 플로팅 오버레이 & 트레이 UI**: `WS_EX_NOACTIVATE` 포커스 비탈취 오버레이 알약창 및 WPF Clear Liquid Glass 대시보드
- **로컬 SQLite 정책·이력 저장**: 외부 네트워크 전송 없이 규칙, 임계치, 집중 세션 통계 및 거부 이력 저장

![AutoDND Floating Overlay](docs/04_implementation_testing/screenshots/overlay.png)

## 프로젝트 구조

```text
AutoDND/
├── AutoDndController.sln
├── docs/
│   ├── 01_planning/                  # 과제 1: 기획 및 타당성 검토 원본 문서
│   ├── 02_requirements/              # 과제 2: 요구사항 명세서(SRS) 원본 문서
│   ├── 03_design/                    # 과제 3: 상세 설계서(SDD) 및 다이어그램 (.mmd / .png)
│   └── 04_implementation_testing/    # 과제 4: 구현·테스트 보고서 및 실행 스크린샷
├── scripts/
│   └── download-model.ps1            # multilingual-e5-small ONNX 모델 다운로드 스크립트
├── src/
│   ├── AutoDndController/            # 핵심 제어 5개 유닛(Sensor/Analyzer/Controller/Actuator/History) & Win32/COM
│   └── AutoDndController.Desktop/    # WPF Desktop UI + 로컬 ONNX 문맥 추론기 + 트레이 호스트
└── tests/
    └── AutoDndController.Tests/      # xUnit 자동화 테스트 18건 (TC-REQ / TC-DES / TC-IMP)
```

## 시작하기

### 요구 환경
- Windows 11 (Windows 10/11 환경, `.NET 9.0 SDK`)

### 1. ONNX 모델 다운로드 (최초 1회)
`model_quantized.onnx`(118MB)는 GitHub 단일 파일 크기 제한으로 저장소에 포함하지 않았습니다. 아래 스크립트로 로컬 `models/` 폴더에 내려받을 수 있습니다.

```powershell
pwsh -ExecutionPolicy Bypass -File .\scripts\download-model.ps1
```
*(또는 Windows PowerShell에서 `powershell -ExecutionPolicy Bypass -File .\scripts\download-model.ps1` 실행)*

### 2. 단위 테스트 실행

```powershell
dotnet test AutoDndController.sln
```

### 3. 데스크톱 앱 실행

```powershell
dotnet run --project src/AutoDndController.Desktop/AutoDndController.Desktop.csproj -c Release
```
