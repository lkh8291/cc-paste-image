<div align="center">

<img src="assets/icon.png" width="120" alt="cc-paste-image"/>

# cc-paste-image

**원격 / 헤드리스 머신에서 돌아가는 Claude Code에 클립보드 스크린샷을 붙여넣기.**

[English](README.en.md) · **한국어**

</div>

터미널에서 돌아가는 Claude Code(SSH, 멀티홉 SSH, VM, WSL)는 붙여넣은 스크린샷을 받지
못해 — 이미지는 **로컬** Windows 클립보드에 있는데 Claude Code는 **원격** 머신에서 돌기
때문이야. `cc-paste-image`는 이 간극을 메워. 이미지를 base64 **텍스트**로 터미널을 통해
보내고, 원격에서 다시 PNG로 디코딩해서 Claude가 읽게 해.

```
[ Windows 클립보드 이미지 ]
      │  ccimg.exe  (트레이 워처: 스크린샷을 CCIMG:v1:<base64> 텍스트 페이로드로 인코딩)
      ▼
[ Claude Code에 붙여넣고 엔터 ]   ← 평범한 텍스트라 어떤 SSH 체인 / VM / WSL 이든 통과
      │  cc-paste-hook.py  (UserPromptSubmit 훅: 디코딩 → PNG 저장, 모델로는 차단)
      ▼
[ Claude Code 머신의 /tmp/cc-clip/img-*.png ]
      │  다음 메시지 → 훅이 Claude에게 그 파일을 가리켜줌
      ▼
[ Claude가 이미지를 읽음 (거대한 base64가 아니라 ~1.5k 이미지 토큰) ]
```

**이 붙여넣기 방식이 기본이야: 설정할 게 없고, 멀티홉 SSH를 포함해 어떤 연결에서도
동작해.** base64는 모델로는 차단되니까(토큰을 안 먹음) 비용은 안 들지만, 엔터를 친 뒤
**transcript에는 그대로 보여** — 훅으로는 가릴 수 없는 Claude Code의 미관상 특성이야.

그 base64 줄이 거슬린다면, 그걸 피하는 **선택적** no-paste 경로가 두 가지 있어:

- **WSL — 설정 0.** `/paste-image`가 Windows 클립보드를 직접 읽어. 붙여넣기 자체가 없음.
- **터널 — 직결 VM용.** `ccimg.exe`가 클립보드를 SSH 리버스 터널로 서빙해서 `/paste-image`가
  붙여넣기 없이 가져와. 단일 홉 VM에선 저렴(설정 한 줄)하지만, **멀티홉에선 그럴 가치가 없어**
  (홉마다 SSH 설정이 필요) — 거긴 그냥 붙여넣어.

자세한 건 **[선택: no-paste 경로](#선택-no-paste-경로)** 참고.

---

## 설치

**두 부분**을 설치해 — Claude Code가 도는 머신에 훅 + 헬퍼, 그리고 (SSH/VM 환경이라면)
Windows에 작은 트레이 앱.

### 1. Claude Code 머신 (원격 / VM / WSL)

```sh
curl -fsSL https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/install.sh | sh
```

`UserPromptSubmit` 훅, `ccgrab` 헬퍼, `/paste-image` 스킬을 설치하고, 훅을
`~/.claude/settings.json`에 등록해(멱등, 백업됨). `python3`가 필요해. 끝나면 **Claude Code를
재시작**해줘.

### 2. Windows (SSH / VM 환경에서만 — WSL은 불필요)

PowerShell에서 실행 — Releases에서 미리 빌드된 `ccimg.exe`를 받아서 실행해:

```powershell
irm https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/windows/install.ps1 | iex
```

또는 [최신 릴리스](https://github.com/lkh8291/cc-paste-image/releases/latest)에서 `ccimg.exe`를
바로 받아 더블클릭해도 돼. 단일 포터블 파일이야(설치 불필요, .NET SDK 불필요).

> 첫 실행 때 SmartScreen 경고가 뜰 수 있어(서명되지 않은 exe):
> **추가 정보 → 실행**. 트레이 아이콘 우클릭 → **Start at login** 으로 항상 켜두면,
> 다시 신경 쓸 일이 없어.

---

## 빠른 시작

### 기본: 붙여넣기 (어디서나 동작, 외울 것 없음)

1. `ccimg.exe`가 트레이에서 실행 중(컬러 아이콘 = watching). *Start at login* 을 켜두면
   항상 떠 있어서 — 연결마다 설정할 게 없어.
2. 스크린샷을 찍어(`Win`+`Shift`+`S`) — 트레이 앱이 자동 인코딩해. 진짜 이미지로도 남으니
   PPT/Word/그림판에도 그대로 붙여넣을 수 있어.
3. **Claude Code에 붙여넣고 → 엔터.** 훅이 디코딩·저장하고, `📎 Saved …` 가 보여.
4. **질문을 입력** → Claude가 이미지를 읽고 답해.

스크린샷 여러 장은 쌓였다가 다음 메시지에서 한 번에 다 읽혀. **멀티홉 SSH**(Windows → mac
→ linux)에서 쓸 경로가 바로 이거야 — 복사, 붙여넣기, 엔터, 끝.

### WSL (Windows → WSL) — 붙여넣기 0, 설정 0

1. 스크린샷을 찍어(`Win`+`Shift`+`S`). *(`ccimg.exe` 불필요.)*
2. Claude Code에서 **`/paste-image`** → Windows 클립보드를 직접 가져와 읽어.

---

## 선택: no-paste 경로

transcript의 base64 줄을 피하는 방법들이야. 저렴한 환경에서만 써 — 그 외엔 위의 붙여넣기가
더 간단해.

### WSL

위에서 다룬 그대로: `/paste-image`가 클립보드를 직접 읽어. 설정할 것 없음.

### 직결 VM (Windows → ssh → VM, 단일 홉)

`ccimg.exe`가 클립보드를 **루프백 전용** HTTP 포트(`127.0.0.1` + `::1`)로 서빙하고, SSH 리버스
터널이 그걸 VM까지 옮겨주면 `/paste-image`가 가져와. `~/.ssh/config`에 한 줄만 박아두면
(다시 칠 필요 없음):

```sshconfig
Host vm
    HostName 10.0.0.5
    RemoteForward 8765 127.0.0.1:8765
```

토큰을 트레이 앱과 맞춰 export해(트레이 → **Copy remote setup** 이 둘 다 적어줌):

```sh
export CC_CLIP_TOKEN=…   # ~/.bashrc 에 추가; 값은 트레이의 "Copy remote setup" 에 있음
```

그 다음: 스크린샷 → `/paste-image`. 붙여넣기 없음, base64 없음.

### 멀티홉 (Windows → mac → linux) — 보통 그럴 가치 없음

리버스 터널은 `ssh` 클라이언트를 실행하는 머신에서 풀리기 때문에, 중첩 체인을 통해 Windows
데몬까지 닿으려면 **홉마다** 포트를 포워딩해야 해. 동작은 하지만 잊어버리기 쉬워서 — **여기선
붙여넣기가 권장 경로야.** 그래도 쓰고 싶다면 양쪽 머신에 `RemoteForward` 를 추가해:

```sshconfig
# Windows  ~/.ssh/config
Host mac
    HostName <mac>
    RemoteForward 8765 127.0.0.1:8765   # mac:8765 → Windows 데몬

# Mac  ~/.ssh/config
Host linux
    HostName <linux>
    RemoteForward 8765 127.0.0.1:8765   # linux:8765 → mac:8765 → Windows 데몬
```

평소대로 접속하면(`ssh mac` 후 `ssh linux`) 포워드가 Windows까지 사슬져. `/paste-image`가
터널에 못 닿으면 무엇을 고쳐야 하는지 정확히 출력해줘 — 그래도 멀티홉 일상 사용은 그냥
붙여넣는 게 나아.

> **보안.** 데몬은 루프백에만 바인드돼 — 절대 `0.0.0.0` 이나 SSH `GatewayPorts` 로 노출하지 마.
> `X-CC-Token`(자동 생성, `HKCU\Software\ccimg` 에 저장)이 접근을 막아주고, 트레이 →
> **Regenerate token** 으로 갱신할 수 있어.

---

## 트레이 앱 (`ccimg.exe`)

| 동작 | 결과 |
|------|------|
| **왼쪽 클릭** | watching 켜기/끄기 — 아이콘이 **회색**(일시정지 ⏸) / **컬러**(watching) 로 바뀜 |
| **더블클릭** | 지금 클립보드 이미지를 즉시 인코딩 |
| **우클릭** | 메뉴(아래) |
| `ccimg.exe --once` | 한 번만 인코딩하고 종료(핫키에 연결) |

우클릭 메뉴: *Watching clipboard* · *Encode clipboard now* · *Serve clipboard for SSH*
(선택적 터널; 기본 켜짐이지만 직접 설정한 경우에만 사용됨) · *Copy remote setup* ·
*Copy curl test command* · *Regenerate token* · *Start at login* · *Exit*.

클립보드가 이미지 **와** base64 텍스트를 동시에 들고 있기 때문에(이미지 포맷을 먼저 등록),
**PPT/Word/그림판**에 붙이면 그림이, **터미널**에 붙이면 base64가 들어가.

---

## 참고 & 한계

- **base64는 엔터 후 transcript에 보여** — 제출한 프롬프트를 Claude Code가 표시하는 거라
  훅으로 가릴 수 없어. 순전히 미관 문제고, 훅이 **모델로는 차단**하니 토큰은 **안** 먹어.
  아예 안 보이게 하려면 위의 WSL이나 VM 터널을 써.
- **토큰:** Claude는 저장된 PNG(~1.5k 이미지 토큰)를 읽어. 100 KB base64를 텍스트로 그냥
  통과시키면 ~45k 토큰 — 20~40배 — 이라서 훅이 차단하는 거야.
- **설정(환경변수):** `CC_CLIP_DIR`(기본 `/tmp/cc-clip`)에 PNG가 저장돼. 선택적 터널은
  `CC_CLIP_PORT`(8765), `CC_CLIP_TOKEN`, `CC_CLIP_HOST`(127.0.0.1), `CC_CLIP_TIMEOUT`(5초)를
  추가로 써 — 이건 데몬과 `-R` 포워드에서 값이 일치해야 해.

---

## 소스에서 빌드 (선택)

CI가 이미 `ccimg.exe`를 게시하지만, Windows에서 로컬 빌드도 가능해(in-box .NET Framework
컴파일러 사용 — SDK 불필요):

```bat
cd windows
build.bat
```

자세한 건 [`windows/README.md`](windows/README.md) 참고.

---

## 제거

- `~/.claude/settings.json` 에서 `UserPromptSubmit` 항목 제거.
- `rm ~/.claude/hooks/cc-paste-hook.py ~/.local/bin/ccgrab`
- `rm -r ~/.claude/skills/paste-image`
- Windows: 트레이 앱 종료, `ccimg.exe` 삭제, (터널을 썼다면) `HKCU\Software\ccimg` 와
  *Start at login* 항목 제거.

## 라이선스

[MIT](LICENSE)
