# Subtitles（多言語オーバーレイ字幕）

このディレクトリは、音声言語（`audio/ja/`, `audio/en/`）とは**独立した多言語字幕定義**を置く場所です。

This directory stores overlay subtitle definitions **independently of voice audio languages** (`audio/ja/`, `audio/en/`).

## ファイル配置
- `subtitles/<lang>.json`: 各言語の字幕定義（例: `ja.json`, `en.json`, `fr.json`, `zh-CN.json`）
- `subtitles/sample/<lang>.json`: 本番字幕ファイルが未配置、または該当クリップキーが未定義の場合に使われるサンプル字幕

## 対応言語コード（ACE COMBAT 8 実機 `Enum /Script/Live.ELanguages` 確定値）
| 値 | 言語 | ファイル名 | `ELanguages::` 正式名 |
| :--- | :--- | :--- | :--- |
| 0 | 英語 | `en.json` | `ELanguages::English` |
| 1 | 繁体字中国語 | `zh-TW.json` | `ELanguages::TraditionalChinese` |
| 2 | フランス語 | `fr.json` | `ELanguages::French` |
| 3 | ドイツ語 | `de.json` | `ELanguages::German` |
| 4 | イタリア語 | `it.json` | `ELanguages::Italian` |
| 5 | 日本語 | `ja.json` | `ELanguages::Japanese` |
| 6 | 韓国語 | `ko.json` | `ELanguages::Korean` |
| 7 | スペイン語 | `es.json` | `ELanguages::Spanish` |
| 8 | ニュートラルスペイン語 | `es-419.json` | `ELanguages::NeutralSpanish` |
| 9 | ポーランド語 | `pl.json` | `ELanguages::Polish` |
| 10 | ブラジルポルトガル語 | `pt-BR.json` | `ELanguages::BrazilianPortuguese` |
| 11 | ロシア語 | `ru.json` | `ELanguages::Russian` |
| 12 | 簡体字中国語 | `zh-CN.json` | `ELanguages::SimplifiedChinese` |

※ 該当言語のファイルがまだ存在しない場合は、自動的に `subtitles/en.json`（→ `subtitles/sample/en.json`）へフォールバックします。
※ 多言語（キリル文字・ハングル・繁体字など）を追加する際は、`config/app.json` の `overlay.fontFamily`（既定 `Noto Sans JP`）での表示も確認してください。

## JSON フォーマット
- `speaker`: 話者名（空文字の場合は搭乗機の `seatRole`: `WSO` / `RIO` / `BN` / `ECMO` / `EWO` を自動表示）
- `events`: イベントごとのデフォルト字幕（翻訳を追加する場合は、まずここだけでも動作します）
- `clips`: `"フォルダ/ファイル名.wav": "字幕テキスト"` による音声ファイル単位の個別字幕（`events` より優先）
