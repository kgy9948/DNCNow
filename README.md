# DropIn

(옛 이름: DNCNow · formerly DNCNow)

**링크로 영상 · 음원을 받고, 가진 파일을 다른 형식으로 바꾸는 Windows 앱 — Download aNd Convert.**
**Download video and audio from links, and convert your files. For Windows 10 / 11.**

**[🌐 웹사이트 · Website](https://kgy9948.github.io/DropIn/)** · [다운로드 · Download](../../releases/latest)

> **받아도 되는 것만 받으세요.** 내가 만들었거나, 받아도 된다고 허락받은 콘텐츠만 받으세요. 사이트의 이용 약관과 저작권법을 지키는 것은 쓰는 사람의 책임입니다. DropIn 은 저작권 보호(DRM)가 걸린 콘텐츠를 받지 않으며, 보호를 푸는 기능도 없습니다.
>
> **Only download what you are allowed to.** Use DropIn for content you made or have permission to download, and follow each site's terms and copyright law. DropIn does not download DRM-protected content and has no feature to remove protection.

<p><img src="docs/img/download-dark.png" width="49%" alt="받기 화면"> <img src="docs/img/convert-light.png" width="49%" alt="변환 화면"></p>

## 기능
**받기**
- 유튜브를 비롯해 [yt-dlp 가 지원하는 사이트](https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md) (1,000곳 이상)
- 영상: MP4 · MKV · WebM · 원본 그대로, 360p ~ 8K / 음원: MP3 · M4A · OGG · Opus · FLAC · WAV · 원본 그대로, 96 ~ 320 kbps
- 재생목록에서 골라 받기 (폴더 · 순서 번호), 링크 여러 개를 한 번에
- 대기열: 진행률 · 속도 · 남은 시간, 취소, 다시 시도(이어받기), 동시에 1 ~ 5개, 속도 제한
- 제목 · 올린 사람 · 챕터 · 표지를 파일에 넣기, 자막(영상 안에 또는 SRT), 받기 전에 형식 직접 고르기
- 저장 위치 바꾸기, 같은 이름이 있으면 번호를 붙여 덮어쓰지 않음, 받는 중인 조각이 폴더에 흩어지지 않음

**변환**
- 음원: MP3 · M4A · WAV · OGG · FLAC · Opus · ALAC · AIFF · WMA · AC-3 / 영상: MP4 · MKV · WebM · MOV · AVI · WMV · GIF
- 여러 파일 · 폴더를 한꺼번에 (끌어다 놓기), 원본은 그대로
- 바꿀 필요가 없으면 다시 압축하지 않고 그대로 옮김 (빠르고 화질 그대로)
- GPU 인코딩 (AMD · NVIDIA · Intel), 안 되면 저절로 CPU 로. H.264 · HEVC · AV1
- 화질 · 크기 · 초당 장면 수 · 음질 · 샘플 레이트 · 채널 · 구간 자르기, HDR 을 H.264 로 바꿀 때 색 맞춤

**실험실** (모두 기본 꺼짐): 복사한 링크 알아채기 · 일부 구간만 받기 · 광고 구간 빼기(SponsorBlock) · 로그인 쿠키 파일 · 재생목록에서 이미 받은 것 건너뛰기 · 목표 크기에 맞춰 변환 · 소리 크기 고르게 · yt-dlp 미리보기 판

그 밖에: 심플 다크 / 심플 라이트 / 자동, 한국어 · English, 포터블, CLI, 앱 자체 업데이트

## 도구
DropIn 은 아래 오픈소스 도구를 **처음 한 번** 공식 GitHub 릴리스에서 받아 씁니다 (약 160 MB). SHA-256 값이 맞을 때만 설치하고, '도구' 화면에서 업데이트합니다. FFmpeg 와 JavaScript 실행기(Deno · Node.js)는 PC 에 있으면 그것을 씁니다.

| 도구 | 하는 일 | 라이선스 |
|---|---|---|
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | 링크에서 받기 | Unlicense |
| [FFmpeg](https://ffmpeg.org) ([BtbN 빌드](https://github.com/BtbN/FFmpeg-Builds)) | 변환 · 합치기 | GPL-3.0 |
| [Deno](https://github.com/denoland/deno) | 유튜브의 화질 목록 읽기 | MIT |

자세한 고지: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)

## CLI
```
dropin get <링크>... [-f mp4|mkv|webm|orig] [--res 1080] [-o 폴더] [--playlist]
dropin get <링크>... -a mp3|m4a|ogg|opus|flac|wav [-b 320] [-o 폴더]
dropin convert <파일>... -f mp3|mp4|wav|ogg|… [-b 192] [--res 720] [--from 0:10] [--to 1:20] [-o 폴더]
dropin info <링크> [--json]
dropin tools [install|update]
```

## 저장하는 것
- 설정 · 대기열 기록: `%APPDATA%\NAMU.LABS\DropIn`, 도구: `%LOCALAPPDATA%\NAMU.LABS\DropIn`
- exe 옆에 `portable.txt` 가 있으면 모두 exe 옆 `data` 폴더에
- 링크와 기록은 이 PC 에만 남습니다. 설정에서 한 번에 지울 수 있습니다.

## 빌드
```
dotnet build -c Release
```
.NET Framework 4.8 (Windows 10 / 11 에 들어 있음). `src/Kit` 은 Now 시리즈 공용 코드입니다.

---

## English
- **Download** from YouTube and [every site yt-dlp supports](https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md): video as MP4, MKV, WebM or original (360p to 8K), audio as MP3, M4A, OGG, Opus, FLAC, WAV or original. Playlists with a picker, queue with progress, cancel and resume, subtitles, cover art, tags, and manual format choice.
- **Convert** files to MP3, M4A, WAV, OGG, FLAC, Opus, ALAC, AIFF, WMA, AC-3, MP4, MKV, WebM, MOV, AVI, WMV or GIF. Batch conversion, stream copy when nothing needs to change, GPU encoding with CPU fallback.
- **Labs** (all off by default): copied-link prompt, partial download, SponsorBlock, cookie file, skip finished playlist items, target file size, loudness, yt-dlp nightly.
- **Tools** (yt-dlp, FFmpeg, Deno) are fetched once from their official GitHub releases, checked against the published SHA-256, and updated inside the app.
- Dark, light and automatic themes; Korean and English; portable mode; command line.

## License
MIT ([LICENSE](LICENSE)). 도구에는 각자의 라이선스가 적용됩니다. The tools keep their own licenses.
