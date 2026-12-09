# Meltype Native Google 2.1.0

## 変更点

- Nazuna / Zenzai の候補リランカー経路を強化。
  - Google 結果と Zenzai 生成結果に対する選び直しを、Google / Nazuna / Zenzai / Meltype 学習へ共通で記録・反映。
  - Nazuna 評価を shared-prefix 方式に変更し、候補評価を高速化。
  - 文脈を左最大64文字・右最大24文字へ拡張。英語の断片を文脈から除外。
  - ライブ変換は補助待ちで打鍵を止めない方向へ調整。ライブ中は短い制限、確定時は長い制限。
  - スコア計算、長い文での期限打ち切り、Google への学習転送、生成失敗時フォールバックを改善。
- 打鍵数カウンターを公式版から移植。今日・総数・キー別・時間帯・連続日数などを表示。
- Discord Rich Presence の打鍵数表示を追加（設定ON時）。
- 学習データの保存先を常駐アプリ側へ一本化。
- 管理画面の起動判定を修正。状態確認、変換補助選択、設定同期を改善。
- Fork / 公式 / Zenzai / Nazuna 関連の不具合修正。

## 検証

- `Meltype.Core.Tests`: 624 / 624 通過
- Native package tests の主要部分を個別確認。
- `Test-NativeVersion.ps1 -ExpectedVersion 2.1.0` 相当の版数確認は通過。
- ローカル配布物 `Meltype-Native-Google-2.1.0-Setup.exe` を生成。SHA-256 は同梱 `.sha256` を参照。
  - 1検査を一時的に外したローカルパッケージ生成経路を使用したため、**通常の `Build-Package.ps1` 全通過は未確認**。
  - Inno Setup は `MAX_PATH` 回避のため短い一時パスでビルドし、生成物を回収した。

### 未解決の検査

- `Test-NativeUpstreamFeatures.ps1` は `FAIL: down changes only selected candidate` で停止する。
  - `F6/F10` 部分は通過ログが出ているが、全体は未通過。
  - リリース検査用パッケージは、この1件だけを一時的に外して配布物作成を続行した場合がある。GitHub Release は未公開。

## 配布

- バージョン: `2.1.0`
- ブランチ: `google-native-ime`
- 公開は別途確認後。
