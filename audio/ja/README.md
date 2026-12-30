# 事前作成音声（WAV）と字幕の配置ルール

このフォルダ配下のイベント名フォルダに `.wav` ファイルを置くだけで、起動時に自動で読み込まれ、無線フィルタ処理＋メモリプリロードが行われます。

`config/app.json` の `language` が `"auto"` の場合、`System.sav` の `VoiceLanguage`（読み取り専用）に自動追従します。日本語以外は `audio/en/` を使用し、未配置のイベントは `audio/sample/en/<event>/`（ビープ音 WAV）→ メモリ生成ビープ音へ自動フォールバックします（日本語音声のまま固定したい場合は `"language": "ja"` を指定してください）。字幕定義は音声フォルダとは独立して `subtitles/<lang>.json` に配置されます。

## 推奨フォーマット
- 形式: **WAV (非圧縮 PCM 16-bit)**
- チャンネル: モノラル推奨（ステレオも起動時に自動でモノラル化されます）
- サンプルレート: `24000 Hz` または `44100 Hz` / `48000 Hz`
- ファイル名: 自由（例: `missile_01.wav`, `missile_02.wav`）。複数置くとランダム再生（直前と同じファイルは連続回避）されます。

## フォルダ一覧
- `sfx/` — `ptt_in.wav` / `ptt_out.wav`（無線開始・終了ビープ）
- `missile_alert/` — ミサイル警報（`MISSILE ALERT` のみ）
- `stall_warning/` — 失速警報（PSM 中は抑止）
- `low_altitude/` — 低高度／対地接近警報（HUD `PULL UP` 表示時のみ）
- `damage_taken/` — 被弾
- `flare_deployed/` — フレア使用
- `flare_low/` — フレア残量低下
- `flare_empty/` — フレア枯渇
- `flare_reloading/` — フレアリロード中（左右ともリロード中に使用試行）
- `high_g/` — 高G負荷（既定 `cooldownMs: 45000`, `chance: 0.25`）
- `low_ammo/` — 残弾低下（機銃・通常ミサイル・SP1・SP2）
- `enemy_destroyed/` — 敵機撃墜・爆弾等による地上目標破壊（既定 `cooldownMs: 35000`, `chance: 0.4`）
- `aircraft_changed/` — 複座機搭乗時（初回のみ。M1・M2 は抑止）

## 字幕の登録（`subtitles/ja.json`）
字幕定義は音声フォルダとは分離され、[../../subtitles/ja.json](../../subtitles/ja.json) に配置されています（詳細は [../../subtitles/README.md](../../subtitles/README.md) を参照）。
- `speaker`: 話者名（空文字の場合は搭乗機の `seatRole`（`WSO` / `RIO` / `BN` / `ECMO` / `EWO`）を自動表示）
- `events`: イベントごとのデフォルト字幕
- `clips`: `"フォルダ/ファイル名.wav": "字幕テキスト"` で音声ファイルごとに個別指定（こちらが優先されます）

## 本物のボイスへの差し替え手順
1. 録音した音声、または音声合成等で事前生成した音声を PCM 16-bit WAV で書き出します。
2. 対応するイベントフォルダ内の `.wav` ファイルを新しい音声ファイルで置き換えます。
3. 必要に応じて `subtitles/ja.json` の `clips` にファイル名と字幕を追加します。
4. `.\scripts\package-mod.ps1 -CoreOnly` を再実行して Core ZIP（`AC8WsoMod-Core-v<version>.zip`）を更新するか、ゲームの `ue4ss\Mods\AC8WsoModCore\companion\audio\ja\` 配下へ配置し、ゲームを再起動すると反映されます。

※ 無線フィルタ（バンドパス・ノイズ・PTT ビープ）の強さや ON/OFF は `config/app.json` の `audio.radioEffect` で調整できます。
