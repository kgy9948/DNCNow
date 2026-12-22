# Changelog

## 1.1.0 (2026-12-22) — 부팅 애니메이션 · Startup animation
- **앱을 켤 때 짧은 부팅 애니메이션**: 화살표가 받침으로 떨어졌다가 다른 형식으로 나갑니다. 이어서 로고 자리에서 원이 열리며 바로 앱 화면이 나옵니다 (약 1.5초)
- **끄기**: 설정 › 화면 의 부팅 애니메이션 항목. 클릭하거나 키를 누르면 그때만 건너뜁니다. Windows 의 애니메이션 효과를 꺼 두었으면 나오지 않습니다

---
- **A short startup animation**: the arrow drops onto the tray and leaves as another format, then a circle opens from the logo onto the app (about 1.5 s)
- **Turn it off** with the startup animation switch in Settings › Display. Click or press a key to skip it once. It does not play when animation effects are off in Windows

## 1.0.0 (2026-12-22) — 첫 공개 · First release
- **받기**: 유튜브와 yt-dlp 가 지원하는 사이트에서 영상(MP4 · MKV · WebM · 원본)과 음원(MP3 · M4A · OGG · Opus · FLAC · WAV · 원본). 화질 · 음질 고르기, 재생목록에서 골라 받기, 자막 · 표지 · 곡 정보, 형식 직접 고르기
- **변환**: MP3 · M4A · WAV · OGG · FLAC · Opus · ALAC · AIFF · WMA · AC-3 · MP4 · MKV · WebM · MOV · AVI · WMV · GIF. 여러 파일 한꺼번에, GPU 인코딩(안 되면 CPU), 구간 자르기, 바꿀 필요가 없으면 그대로 옮기기
- **대기열**: 진행률 · 속도 · 남은 시간, 취소, 다시 시도(이어받기), 저장 위치 바꾸기
- **도구**: yt-dlp · FFmpeg · Deno 를 공식 배포처에서 받아 SHA-256 확인, 앱 안에서 업데이트
- **실험실** 8가지 (모두 기본 꺼짐)
- 심플 다크 / 심플 라이트 / 자동, 한국어 · English, 포터블, CLI

---
- **Download** video and audio from YouTube and every site yt-dlp supports, with quality choice, a playlist picker, subtitles, cover art, tags and manual format selection
- **Convert** between 17 audio and video formats, in batches, with GPU encoding (CPU fallback), trimming and stream copy
- **Queue** with progress, speed, time left, cancel, resume, and a save folder you choose
- **Tools** (yt-dlp, FFmpeg, Deno) come from their official releases, are checked by SHA-256 and update inside the app
- Eight **Labs** features, all off by default
- Dark, light and automatic themes, Korean and English, portable mode, command line
