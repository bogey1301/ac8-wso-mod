# Sample / Fallback Audio (English)

このディレクトリには、英語音声ファイル（`audio/en/<event>/*.wav`）が**未配置**のときに自動で使用されるサンプル／ダミー音声が格納されています（サンプル英語字幕は `subtitles/sample/en.json` に配置）。

This directory holds sample/dummy fallback audio assets used automatically when real English voice files (`audio/en/<event>/*.wav`) are missing. Sample English subtitles live under `subtitles/sample/en.json`.

- 音声ファイル（PCM 16-bit / 24000 Hz / Mono）: イベントごとに異なる音程・パターンのビープ音
- `sfx/ptt_in.wav`, `sfx/ptt_out.wav`: サンプル PTT ビープ音

本番の英語音声を `audio/en/<event>/` に配置すると、そのイベントから自動的に本番音声が優先再生されます（この `sample/` フォルダを削除した場合でも、コンパニオンはメモリ生成のダミービープ音へ自動フォールバックします）。
