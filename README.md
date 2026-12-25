<p align="center">
  <img src="docs/images/logo.png" width="340" alt="Meltype"><br>
  <sub>Logo by <a href="https://github.com/Crysta1221">@Crysta1221</a></sub>
</p>

<h1 align="center">Meltype Native for Windows</h1>

<p align="center">
  <strong>日本語と英語を切り替えずに入力。いつもの Google 日本語入力の辞書が使えます。</strong><br>
  Windows 10 / 11（x64）向けの <a href="https://github.com/yksr-melt/Meltype">Meltype</a> 非公式フォークです。
</p>

<p align="center">
  <a href="https://github.com/AoneSenbongi/Meltype/releases/latest"><b>最新版をダウンロード</b></a>　·　
  <a href="#インストール">インストール</a>　·　
  <a href="#基本操作">基本操作</a>　·　
  <a href="#設定と更新">設定と更新</a>
</p>

![日英混在の変換例。kyouha google de kensaku → 今日はgoogleで検索。ローマ字補正の例。onegaishimsu → お願いします。](docs/images/native-typing.svg)

英単語は英字のまま残し、日本語の部分を変換します。下の例では、PC 内で動く zenz がローマ字の打ち間違いを補正しています。変換結果は文脈や辞書によって変わります。

## インストール

![Google 日本語入力を入れる → Meltype の Setup.exe を開く → メモ帳で変換を試す](docs/images/native-start.svg)

1. [Google 日本語入力](https://www.google.co.jp/ime/) で日本語を打てることを確認します。従来の Meltype 常駐版を使っている場合は、先に終了してください。
2. [最新版の Assets](https://github.com/AoneSenbongi/Meltype/releases/latest) で **ファイル名の末尾が `-Setup.exe` のもの**をダウンロードして開き、Windows の管理者確認で「はい」を選びます。
3. メモ帳で `kyou` と打ち、<kbd>Space</kbd> で「今日」を選び、<kbd>Enter</kbd> で確定します。入力方法が違うときは <kbd>Win</kbd> + <kbd>Space</kbd> で Meltype に切り替えます。

変換補助のモデルと実行環境は同梱しています。zenz の補正には AVX2 対応の CPU が必要です。[補正の仕組みと制限](docs/ZENZ.txt)

## 基本操作

### 欲しい候補が出ないときは、区切りを変える

「に」と「だい」に分かれて「荷台」が出ないときは、「に」を選んで <kbd>Shift</kbd> + <kbd>→</kbd> で範囲を広げます。

![に｜だい → にだい → 荷台。範囲を広げると Google 日本語入力から候補を取得し直します。](docs/images/native-2-boundary.svg)

### 丸括弧の中から外へ移動する

入力設定で全角の丸括弧と、確定後にカーソルを内側へ移す設定を有効にします。図のピンクの縦線がカーソルです。

![（│）で Enter を押すと ()│ に変わります。中に「今日」を入力して確定すると（今日）│になります。](docs/images/native-parentheses.svg)

> LINE と Discord では、確定後もカーソルが内側に残ることがあります。両アプリでの解消は未確認です。

### よく使うキー

| やりたいこと | 操作 |
| --- | --- |
| 変換候補を選んで確定する | <kbd>Space</kbd> → <kbd>Enter</kbd> |
| 変換中に前後の文節を選ぶ | <kbd>←</kbd> / <kbd>→</kbd> |
| 文節を縮める・広げる | <kbd>Shift</kbd> + <kbd>←</kbd> / <kbd>→</kbd> |
| 予測候補を順に選ぶ・逆に選ぶ | <kbd>Tab</kbd> / <kbd>Shift</kbd> + <kbd>Tab</kbd> |
| 自動判別と英語入力を切り替える | <kbd>半角/全角</kbd> |
| 確定した文字を変換し直す | 文字を選択して <kbd>変換</kbd>。<kbd>Esc</kbd> で元に戻す |

[定型文を登録する](docs/NATIVE_SNIPPETS.md) · [入力モードを使い分ける](docs/NATIVE_INPUT_MODE.md)

## 設定と更新

スタートメニューの「Meltypeの管理画面」を開きます。右側は下にスクロールできます。画像は旧版のため、項目の配置が異なる場合があります。

![Meltype の管理画面。起動や辞書管理、入力設定の変更ができます。](docs/images/native-2-settings.png)

| 目的 | 管理画面での操作 |
| --- | --- |
| 括弧やキー操作を変える | 項目を変更して「入力設定を保存」 |
| 句読点を変える | 組み合わせを選んで「句読点を保存」 |
| 更新する | 「最新版を確認」。更新後は入力に使うアプリを完全に終了して開き直す |
| 通常の Google 日本語入力に戻す | 「停止してGoogleに戻る」 |

変換には Google 日本語入力を使います。管理画面から Microsoft IME に切り替えることもできます。[変換エンジンの違い](docs/NATIVE_ENGINE_MODE.md)

「変換の補助」では Nazuna と Zenzai を選べます。

<details>
<summary><b>辞書・学習履歴の保存先と通信</b></summary>

![Google 日本語入力が辞書と学習履歴を、Meltype が入力設定や予測履歴、定型文を PC 内に保存します。](docs/images/native-2-data.svg)

日英判定・変換・モデル推論は PC 内で行います。更新の確認と取得には GitHub を使います。Google 日本語入力の通信設定は別です。

学習を停止しても既存の履歴は残ります。Windows のアプリ一覧から削除しても、Google の辞書・学習履歴とバックアップは残ります。バックアップには個人情報が含まれるため、そのまま公開しないでください。

</details>

<details>
<summary><b>本家との違い・不具合の報告</b></summary>

本家の自動判別と辞書を基に、Google 日本語入力との連携、Windows の入力サービス、管理画面を追加しました。本家の子音略入力やクリップボードからの候補追加など、一部の機能には対応していません。[対応範囲と詳しい操作](README.txt)

Google 日本語入力との連携は非公式のため、Google 側の更新で接続できなくなる可能性があります。[不具合を報告する](https://github.com/AoneSenbongi/Meltype/issues)際は、版番号、アプリ名、入力手順、期待した結果と実際の結果を添えてください。

</details>

## 出典とライセンス

[本家 Meltype](https://github.com/yksr-melt/Meltype) を基に、[lnkiai 氏の IME 版](https://github.com/lnkiai/Meltype/releases/tag/ime-1.0.1-2) も参考にしています。Google および本家作者の公式配布版ではありません。

[GPL v3 以降](LICENSE) · [第三者のライセンス](THIRD-PARTY-NOTICES.md) · [リリース履歴](https://github.com/AoneSenbongi/Meltype/releases)

インストーラーには、対応するソースコードを `corresponding-source.zip` として同梱しています。
