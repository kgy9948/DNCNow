# Changelog

## 1.2.1 (2026-12-25) — 창 크기와 업데이트 고침 · Window size and update fixes
- 받는 동안 창을 최소화하거나 최대화했다가 되돌리면 그때마다 창이 길어지던 문제를 고쳤습니다
- 앱 안에서 업데이트하면 지금 쓰는 DropIn 이 그 자리에서 바뀝니다. 모든 사용자용으로 폴더를 직접 골라 설치했을 때 사용자 폴더에 하나 더 깔리고 쓰던 것은 옛 버전으로 남던 문제를 고쳤습니다

---
- The window no longer gets taller each time you minimise or maximise it and bring it back
- Updating from inside the app now replaces the DropIn you use. If it was installed for all users in a folder of your choice, a second copy went into your user folder and the one in use stayed old

## 1.2.0 (2026-12-25) — 새 이름 DropIn · New name: DropIn
- **DNCNow 의 이름이 DropIn 으로 바뀌었습니다.** 설정과 기록은 그대로 이어집니다. 옛 명령 `dncnow` 도 계속 쓸 수 있습니다
- 아이콘 · 시작 애니메이션 · 강조 색을 새로 만들었습니다
- **업데이트한 뒤 다시 켜기** (설정 › 업데이트): 업데이트가 끝나면 쓰던 상태로 다시 켤지 고릅니다
- 받아 둔 도구(yt-dlp · FFmpeg · Deno)는 다시 받지 않고 그대로 씁니다. 다운로드 폴더에 DNCNow 폴더가 있으면 계속 그곳에 받습니다
- 업데이트로 받은 파일이 릴리스에 적힌 SHA-256 과 다르면 지우고 설치하지 않습니다

---
- **DNCNow is now DropIn.** Your settings and history carry over, and the old `dncnow` command keeps working
- New icon, start animation and accent colour
- **Reopen after an update** (Settings › Updates): choose whether the app comes back the way it was
- The tools you already have (yt-dlp, FFmpeg, Deno) are kept, not downloaded again. If your Downloads folder has a DNCNow folder, files keep going there
- A downloaded update that does not match the SHA-256 of the release is deleted, not installed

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
