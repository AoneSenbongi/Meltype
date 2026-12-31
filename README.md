# Meltype Native for Windows

Google 日本語入力のユーザー辞書や学習履歴をそのまま使える、[Meltype](https://github.com/yksr-melt/Meltype) の非公式 Windows 版です。

**[Windows 10 / 11（x64）版をダウンロード](https://github.com/AoneSenbongi/Meltype/releases/latest)**　 [インストール](#インストール) · [基本操作](#基本操作) · [設定と更新](#設定と更新) · [変換補助](#変換補助)

![kyouhagoogledekensaku と続けて入力すると、今日はgoogleで検索 に変換される例](docs/images/ime-mixed.svg)

青い部分は英字のまま残ります。ローマ字を打ち間違えたときは、PC 内で動く zenz が `onegaishimsu` を「お願いします」、`sumimasne` を「すみません」のように補正することもあります。

## インストール

1. [Google 日本語入力](https://www.google.co.jp/ime/) で日本語を打てることを確認します。従来の Meltype 常駐版を使っている場合は、先に終了してください。
2. [最新版の Assets](https://github.com/AoneSenbongi/Meltype/releases/latest) で **ファイル名の末尾が `-Setup.exe` のもの**をダウンロードして開き、Windows の管理者確認で「はい」を選びます。
3. メモ帳で `kyou` と打ち、<kbd>Space</kbd> で「今日」を選び、<kbd>Enter</kbd> で確定します。入力方法が違うときは <kbd>Win</kbd> + <kbd>Space</kbd> で Meltype に切り替えます。

変換補助のモデルと実行環境は同梱しています。zenz の補正には AVX2 対応の CPU が必要です。[補正の仕組みと制限](docs/ZENZ.txt)

## 基本操作

### 「荷台」が候補に出てこないとき

「に」と「だい」に分かれていたら、「に」を選んで <kbd>Shift</kbd> + <kbd>→</kbd> で範囲を広げます。青い下線が選択中の文節です。

![「トラックのにだいに積む」の「に」から「にだい」まで選択を広げ、Space で「荷台」を選ぶ](docs/images/ime-selection.svg)

区切りを変えると、Google 日本語入力がその範囲の候補を出し直します。英語と判定された部分も、日本語の読みがあれば同じ操作で変換し直せます。

### 丸括弧の中で確定するとき

全角の丸括弧と、確定後にカーソルを内側へ移す設定を有効にした例です。赤い線がカーソルです。

![空の（│）は Enter で半角の ()│ に変わります。（今日│）は全角のまま（今日）│になります。](docs/images/ime-caret.svg)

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

変換には Google 日本語入力を使います。管理画面の「変換エンジン」で Microsoft IME または Meltype Core V2 に切り替えられます。Core V2 は同梱辞書で変換し、Google 日本語入力の学習履歴は使いません。[変換エンジンの違い](docs/NATIVE_ENGINE_MODE.md)

## 変換補助

スタートメニューから「Meltypeの管理画面」を開き、「変換補助」で Nazuna、Zenzai、なし（初期設定）から選びます。選択すると自動で保存され、入力先に戻ると反映されます。

| こんなとき | 設定 | 変換の仕方 |
| --- | --- | --- |
| 欲しい単語は候補にあるのに、いつも下の方に出る | **Nazuna** | 前後の文章を手がかりに、文節ごとの候補を並べ替えます。 |
| 候補にない表記も試したい | **Zenzai** | 直前の文章と読みから、新しい変換案を作ります。 |
| 補助による違いを比べたい | **なし** | Nazuna と Zenzai による候補の変更を止めます。 |

### Nazuna で候補の順番を変える

例えば「ちゅうしゃ」の候補に「駐車」と「注射」があるとします。同じ読みでも、周りの言葉によって優先する候補が変わります。

| 入力した文 | 優先する候補の例 |
| --- | --- |
| 病院で **ちゅうしゃ** を打つ | 注射 |
| スペースを探すために **ちゅうしゃ** | 駐車 |

Google 日本語入力で長い文節がひとまとまりになり、単語ごとに候補を比べにくいときは、「Nazunaの文節を細かくする」を試せます。応答に時間がかかる場合があるため、初期設定ではオフです。[「Nazuna判定ログ」の見方](docs/NAZUNA_DIAGNOSTICS.md)

### Zenzai で別の表記を試す

例えば「きょう｜は｜はれ」という区切りに対して、Zenzai が「今日は晴れ」と提案したとします。元の読みと区切りに「今日｜は｜晴れ」を対応づけられれば、その表記を使えます。対応づけられない場合は、生成した案を採用しません。以前に選び直して学習した表記がある場合は、そちらを優先します。

### zenz の誤字補正との違い

「なし」にしても、`onegaishimsu` を「お願いします」に直すような [zenz の誤字補正](docs/ZENZ.txt) は別に動きます。誤字補正を使うために Zenzai を選ぶ必要はありません。

Nazuna と Zenzai のモデルはインストーラーに同梱しています。どちらも PC 内で動きます。ライブ変換では先に通常の変換結果を表示し、補助の結果は次の変換で反映されることがあります。

<details>
<summary><b>辞書・学習履歴の保存先と通信</b></summary>

Google 日本語入力は辞書と学習履歴を、Meltype は入力設定・予測履歴・定型文を PC 内に保存します。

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
