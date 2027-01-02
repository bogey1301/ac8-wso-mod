# AC8 WSO Radio Companion (`ac8-wso`)

[English README](README.en.md)

**ACE COMBAT 8: WINGS OF THEVE**（シングルプレイ／オフライン専用）向けの **WSO（兵装システム士官）無線音声・字幕オーバーレイ MOD** です（音声・字幕のみ。自動操縦・自動射撃・自動フレア等の操作自動化機能はありません）。

- **Node.js 不要・2 ファイル構成配布**: 実行ファイルのみの `Companion` ZIP と Lua スクリプト／設定／音声／字幕の `Core` ZIP を **ACE8 Mod Launcher** に登録するだけで、ゲーム起動時に `AC8WsoCompanion.exe` が自動起動し、ゲーム終了時に自動終了します。
- **複座機搭乗時のみ有効化**: `F-14A` / `F-14D` / `F-15E` / `F/A-18F` / `F-4E` / `MiG-31B` / `A-6E` / `Su-34` / `Su-30SM -MHY-` / `EA-6B` / `EA-18G`
- **自然な無線表現**:
  - 航空無線風 DSP フィルタ（バンドパス・サチュレーション・ノイズ・PTT ビープ）をメモリ上で自動適用
  - 本編の無線セリフ（ポートレートあり／なし両方）中は自動で音量を下げる（途中から被った場合は 60ms かけて下げたまま維持）
  - 部隊カラー（ミントグリーン `#63F0A8`）＋ `<< セリフ >>` の透過オーバーレイ字幕（クリック透過・フォーカス非取得・カットイン／カットアウト）
  - **音声・字幕言語の自動切替**: 日英両方の音声（`audio/ja/`・`audio/en/`）を同梱し、ゲーム内の `VoiceLanguage` / `SubtitleLanguage`（`System.sav`、読み取り専用）に自動追従。`audio/en/` 未配置イベントがある場合は `audio/sample/en/` のサンプルビープ音（さらに未配置時はメモリ生成ビープ音）へ自動フォールバック
- **除外シーン対応**:
  - プロローグ（内部 `PL_Mission001`）、特定ストーリーミッション（内部 `PL_Mission015` 等）、エンディング／シネマティクス、インゲームカットシーン、ブリーフィング前 `_Opening` マップ
  - 空中給油（`weapon_disabled`）、着陸／着艦（`landing`）、離陸／発艦（`takeoff`：初回のみ `CLEARED FOR TAKEOFF` 等で搭乗セリフを 1 回許可、途中着陸→再離陸では再発火なし）
  - M1（`PL_Mission002`）・M2（`PL_Mission003`）は通常イベントのみ有効化し、搭乗セリフのみ抑止
  - ポストストールマニューバ（PSM）中は失速警報を抑止
- **発話頻度制御**: イベント個別クールダウン、グローバル最小間隔（`globalCooldownMs`）、低優先度イベントの確率抽選（`chance`）に対応
- **外部ライブラリ依存ゼロ**: Windows 標準 `.NET Framework 4.x` (`csc.exe`) と UE4SS Lua のみで動作

---

## 導入方法（配布 ZIP / ACE8 Mod Launcher）

本 MOD は更新頻度とセキュリティ審査を分けるため、以下の **2 ファイル構成** で配布しています（どちらも **ACE8 Mod Launcher** にそのまま登録可能です）。

1. **`AC8WsoMod-Companion-v0.1.0.zip`**（ルート `AC8WsoModCompanion/`）— 実行ファイル（`AC8WsoCompanion.exe` / `AC8WsoLauncher.dll`）＋ Launcher 認識用スタブのみ
2. **`AC8WsoMod-Core-v0.2.0.zip`**（ルート `AC8WsoModCore/`）— Lua スクリプト・設定・音声・字幕データのみ（`.exe` / `.dll` 不含）

### 手順
1. **RE-UE4SS (experimental)** とオフライン用 EAC 無効化環境を準備します（**ACE8 Mod Launcher** の Modded モード利用を推奨）。
2. 上記 **2 つの ZIP の両方** を導入します（**初回導入時は必須**）。
   - **ACE8 Mod Launcher を使う場合（推奨）**: 両方の ZIP をそのままドラッグ＆ドロップで登録し、`SCRIPT MODS` に表示される **`AC8WsoModCore`** と **`AC8WsoModCompanion`** の両方を有効（ON）にしてください（別フォルダに分かれたままで自動連携して動作します）。
   - **手動展開の場合**: 両方の ZIP を展開し、以下へ配置してください。
     ```text
     <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoModCore\
     <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoModCompanion\
     ```
3. ゲームを起動すると `AC8WsoCompanion.exe` が自動起動します（コンソールウィンドウは表示されません）。
4. オーバーレイ字幕を表示する場合は、ゲームの画面モードを **ボーダレスウィンドウ** または **ウィンドウモード** に設定してください（排他的フルスクリーンでは表示されません）。

※ 今後の小更新（スクリプト・設定・音声・字幕の更新）では、通常 **`AC8WsoMod-Core-vX.Y.Z.zip`** のみ更新すれば利用できます（`AC8WsoModCompanion` はそのまま維持できます）。

### アンインストール
ACE8 Mod Launcher で **`AC8WsoModCore`** と **`AC8WsoModCompanion`** を無効化／削除するか、`ue4ss\Mods\` 配下の両フォルダを削除するだけで元に戻ります。

---

## 設定カスタマイズ（`companion\config\` ・ `companion\subtitles\`）

| ファイル | 主な設定項目 |
| :--- | :--- |
| `app.json` | 音声言語（`language`: `"auto"` でゲーム内 `VoiceLanguage` に自動追従、`"ja"` / `"en"` で固定）、字幕言語（`subtitleLanguage`: `"auto"` でゲーム内字幕言語に自動追従、`"ja"` / `"en"` で固定）、WSO ボイス音量（`masterVolume`、既定 `0.65`）、無線フィルタ・PTT ビープ（`radioEffect`：`pttInGapMs`, `pttOutEnabled`, `pttOutGapMs` 含む）、本編無線中に自動で下げる音量設定（`ducking.volumeMultiplier`、既定 `0.65` / `fadeDownMs`）、発話間隔（`globalCooldownMs`）、オーバーレイ字幕（`overlay.enabled`, `topRatio`, `fontFamily`, `fontSize`, `speakerColor`, `textColor`, `lingerMs`, `fadeInMs`, `fadeOutMs`） |
| `events.json` | イベントごとの `enabled`, `priority`, `interrupt`, `cooldownMs`, `chance` |
| `aircraft.json` | 複座機判定テーブル（`enabled`, `seatRole`, `patterns`） |
| `exclusions.json` | 除外ミッション／マップ、搭乗セリフ抑止ミッション（`suppressIntroMissions`） |
| `companion\subtitles\ja.json` / `en.json` など | オーバーレイ字幕テキスト（音声 `audio\{ja,en}\` とは独立して多言語ファイルを追加可能。`clips` で WAV ごと、`events` でイベント単位のデフォルトを指定。未対応言語は `en.json` → `sample\en.json` へフォールバック） |

### 音量・本編無線中の自動音量低減・音声／字幕言語の調整例（`companion\config\app.json`）
設定変更後はゲームを再起動すると反映されます。
```json
{
  "language": "auto",
  "subtitleLanguage": "auto",
  "audio": {
    "masterVolume": 0.65,
    "ducking": {
      "enabled": true,
      "volumeMultiplier": 0.65
    }
  }
}
```
- `language`: `"auto"`（ゲーム側の `System.sav` の `VoiceLanguage` に自動追従。日本語以外は `audio/en/` を使用し、未配置イベントがある場合は `audio/sample/en/` のサンプルビープ音・さらに未配置時はメモリ生成ビープ音へフォールバック）、`"ja"`、`"en"`
- `masterVolume`: WSO ボイス全体の音量（`0.0`〜`1.0`）
- `ducking.volumeMultiplier`: 本編の無線セリフ再生中に自動で下げる音量倍率（`0.65` = 65%）
- `subtitleLanguage`: `"auto"`（ゲーム側の `System.sav` の `SubtitleLanguage` に自動追従。`subtitles\<lang>.json` が存在すればその言語、未配置時は `en.json` → `sample\en.json` へフォールバック）、`"ja"`、`"en"` など

※ 動作ログは `companion\runtime\companion.log` に英語で出力されます（2MB 超過で自動ローテーション）。

---

## 開発・ビルド手順

```powershell
# 単一バイナリ (bin\AC8WsoCompanion.exe) をビルド
.\scripts\build-companion.ps1

# 配布用 2 ファイル ZIP を生成（Companion / Core を分離出力、公開設定: debug_log / probe_hotkey_enabled を false 化・probe.lua 除外）
.\scripts\package-mod.ps1

# Core ZIP のみ生成（Companion のバイナリ更新が不要な場合）
.\scripts\package-mod.ps1 -CoreOnly

# Companion ZIP のみ生成（バージョンを個別指定することも可能）
.\scripts\package-mod.ps1 -CompanionOnly -CompanionVersion 0.1.0

# 開発用デバッグログ・F8/F9 ホットキー・probe.lua を維持したままパッケージ化
.\scripts\package-mod.ps1 -KeepDebug

# ゲームの ue4ss\Mods\ へ公開設定版（AC8WsoModCore / AC8WsoModCompanion の 2 フォルダ）を直接配置
.\scripts\install-mod.ps1 -Standalone
```

音声ファイルの差し替えルールは [audio/ja/README.md](audio/ja/README.md)、多言語字幕の追加・編集ルールは [subtitles/README.md](subtitles/README.md) を参照してください。

---

## クレジット・ライセンス

- **音声変換**: [Seed-VC](https://github.com/Plachtaa/seed-vc)（GPL-3.0）※ツールとして音声変換に使用しており、Seed-VC 本体のコードは同梱していません。
- **音声合成・参照声生成**: [Qwen3-TTS](https://github.com/QwenLM/Qwen3-TTS)（Apache 2.0）
  - 同梱している `audio/en/` の音声は、Qwen3-TTS（`CustomVoice` / `ryan`）で生成したガイド音声を、Qwen3-TTS（`VoiceDesign`）で設計したオリジナル声質をターゲットとして Seed-VC で変換した合成音声です。
  - 同梱している `audio/ja/` の音声は、作者本人の録音音声をガイドとして、上記と同じオリジナル声質をターゲットに Seed-VC で変換した音声です。

## 注意事項

- 本 MOD は個人制作の**非公式ファンメイド MOD** です。ゲーム開発元・パブリッシャーとは一切関係ありません。
- EasyAntiCheat 無効化および UE4SS 導入は**シングルプレイ／オフライン専用**です。オンラインモードをプレイする際は必ず ACE8 Mod Launcher で Unmodded モードへ切り替えるか、MOD・UE4SS を無効化してください。
