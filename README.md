# AC8 WSO Companion (`ac8-wso`)

[English README](README.en.md)

**ACE COMBAT 8: WINGS OF THEVE**（シングルプレイ／オフライン専用）向けの **WSO（兵装システム士官）音声・字幕オーバーレイ MOD** です。

- **単一 `.exe` 同梱・Node.js 不要**: UE4SS MOD（`AC8WsoMod`）を **ACE8 Mod Launcher** または `ue4ss\Mods\` に配置するだけで、ゲーム起動時に `AC8WsoCompanion.exe` が自動起動し、ゲーム終了時に自動終了します。
- **複座機搭乗時のみ有効化**: `F-14A` / `F-14D` / `F-15E` / `F/A-18F` / `F-4E` / `MiG-31B` / `A-6E` / `Su-34` / `Su-30SM -MHY-` / `EA-6B` / `EA-18G`
- **自然な無線表現**:
  - 航空無線風 DSP フィルタ（バンドパス・サチュレーション・ノイズ・PTT ビープ）をメモリ上で自動適用
  - 本編の無線セリフ（ポートレートあり／なし両方）中は自動ダッキング（途中から被った場合は 60ms フェードダウンで下げたまま維持）
  - 部隊カラー（ミントグリーン `#63F0A8`）＋ `<< セリフ >>` の透過オーバーレイ字幕（クリック透過・フォーカス非取得・カットイン／カットアウト）
- **除外シーン対応**:
  - プロローグ（内部 `PL_Mission001`）、特定ストーリーミッション（内部 `PL_Mission015` 等）、エンディング／シネマティクス、インゲームカットシーン、ブリーフィング前 `_Opening` マップ
  - 空中給油（`weapon_disabled`）、着陸／着艦（`landing`）、離陸／発艦（`takeoff`：初回のみ `CLEARED FOR TAKEOFF` 等で搭乗セリフを 1 回許可、途中着陸→再離陸では再発火なし）
  - M1（`PL_Mission002`）・M2（`PL_Mission003`）は通常イベントのみ有効化し、搭乗セリフのみ抑止
  - ポストストールマニューバ（PSM）中は失速警報を抑止
- **発話頻度制御**: イベント個別クールダウン、グローバル最小間隔（`globalCooldownMs`）、低優先度イベントの確率抽選（`chance`）に対応
- **外部ライブラリ依存ゼロ**: Windows 標準 `.NET Framework 4.x` (`csc.exe`) と UE4SS Lua のみで動作

---

## 導入方法（配布 ZIP / ACE8 Mod Launcher）

1. **RE-UE4SS (experimental)** とオフライン用 EAC 無効化環境を準備します（**ACE8 Mod Launcher** の Modded モード利用を推奨）。
2. `.\scripts\package-mod.ps1` で生成した `dist\AC8WsoMod-v0.1.0.zip` を **ACE8 Mod Launcher** に登録するか、展開した `AC8WsoMod` フォルダを以下へ配置します。
   ```text
   <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoMod\
   ```
3. ゲームを起動すると `companion\AC8WsoCompanion.exe` が自動起動します（コンソールウィンドウは表示されません）。
4. オーバーレイ字幕を表示する場合は、ゲームの画面モードを **ボーダレスウィンドウ** または **ウィンドウモード** に設定してください（排他的フルスクリーンでは表示されません）。

### アンインストール
`ue4ss\Mods\AC8WsoMod\` フォルダを削除（または ACE8 Mod Launcher で無効化）するだけで元に戻ります。

---

## 設定カスタマイズ（`companion\config\`）

| ファイル | 主な設定項目 |
| :--- | :--- |
| `app.json` | 字幕言語（`subtitleLanguage`: `"auto"` でゲーム内字幕言語に自動追従、`"ja"` / `"en"` で固定）、WSO ボイス音量（`masterVolume`、既定 `0.4`）、無線フィルタ・PTT ビープ（`radioEffect`：`pttInGapMs`, `pttOutEnabled`, `pttOutGapMs` 含む）、本編無線中のダッキング（`ducking.volumeMultiplier`、既定 `0.65` / `fadeDownMs`）、発話間隔（`globalCooldownMs`）、オーバーレイ字幕（`overlay.enabled`, `topRatio`, `fontFamily`, `fontSize`, `speakerColor`, `textColor`, `lingerMs`, `fadeInMs`, `fadeOutMs`） |
| `events.json` | イベントごとの `enabled`, `priority`, `interrupt`, `cooldownMs`, `chance` |
| `aircraft.json` | 複座機判定テーブル（`enabled`, `seatRole`, `patterns`） |
| `exclusions.json` | 除外ミッション／マップ、搭乗セリフ抑止ミッション（`suppressIntroMissions`） |
| `audio\ja\subtitles.json` / `audio\en\subtitles.json` | オーバーレイ字幕テキスト（日本語／英語。`clips` で WAV ごと、`events` でイベント単位のデフォルトを指定） |

### 音量・ダッキング・字幕言語の調整例（`companion\config\app.json`）
設定変更後はゲームを再起動すると反映されます。
```json
{
  "subtitleLanguage": "auto",
  "audio": {
    "masterVolume": 0.4,
    "ducking": {
      "enabled": true,
      "volumeMultiplier": 0.65
    }
  }
}
```
- `masterVolume`: WSO ボイス全体の音量（`0.0`〜`1.0`）
- `ducking.volumeMultiplier`: 本編の無線セリフ再生中に下げる倍率（`0.65` = 65%）
- `subtitleLanguage`: `"auto"`（ゲーム側の `System.sav` の `SubtitleLanguage` に自動追従。日本語以外は英語字幕を表示）、`"ja"`、`"en"`

※ 動作ログは `companion\runtime\companion.log` に英語で出力されます（2MB 超過で自動ローテーション）。

---

## 開発・ビルド手順

```powershell
# 単一バイナリ (bin\AC8WsoCompanion.exe) をビルド
.\scripts\build-companion.ps1

# 配布用フォルダ・ZIP を生成（VERSION 反映、公開設定: debug_log / probe_hotkey_enabled を false 化・probe.lua 除外）
.\scripts\package-mod.ps1

# 開発用デバッグログ・F8/F9 ホットキー・probe.lua を維持したままパッケージ化
.\scripts\package-mod.ps1 -KeepDebug

# ゲームの ue4ss\Mods\AC8WsoMod へ公開設定版を直接配置
.\scripts\install-mod.ps1 -Standalone
```

音声ファイルの差し替えルールは [audio/ja/README.md](audio/ja/README.md) を参照してください。

---

## クレジット・ライセンス

- **音声変換**: [Seed-VC](https://github.com/Plachtaa/seed-vc)（GPL-3.0）※ツールとして作者本人の音声を変換するために使用しており、Seed-VC 本体のコードは同梱していません。
- **音声モデル**: 阿井田 茂（制作：古山キリヲ / AivisSpeech / ACML 1.0）
  - 同梱している `audio/ja/` の音声は上記モデルを用いて生成・変換した**非公式の合成音声**です。話者・制作者・公式関係者とは一切関係ありません。
  - Aivis Common Model License (ACML) 1.0（日本語のみが正文）に基づき利用・配布しています。

## 注意事項

- 本 MOD は個人制作の**非公式ファンメイド MOD** です。ゲーム開発元・パブリッシャー・音声モデル制作者および本人とは一切関係ありません。
- EasyAntiCheat 無効化および UE4SS 導入は**シングルプレイ／オフライン専用**です。オンラインモードをプレイする際は必ず ACE8 Mod Launcher で Unmodded モードへ切り替えるか、MOD・UE4SS を無効化してください。
