# NativeWindows の Core V2 対応

管理画面の「変換エンジン」で「Meltype Core V2」を選び、入力先に戻ると、新しい接続から切り替わる。Google 日本語入力と Microsoft IME の設定は維持する。初期値は Google 日本語入力。

## 取り込み範囲

公式 v1.9.1（a489f60c8）を含む main の 4ddbcdcc5 から Meltype.Engine と辞書を取り込んだ。Native 版の従来の Core は 1.3.0 が基準。V2 のコードは src/Meltype.Core/Engine に置き、.NET 10 で同じ DLL に組み込む。配布用コンパイラでも動くよう、NumberNotation の数字判定に生成済みの正規表現と同じパターンを使う。

V2 はかな漢字変換、候補、再変換の読み取りに同梱辞書を使う。日英判定は標準設定のローマ字入力で、英字のみの区間（最大256文字）に適用する。保護対象の文字列、記号を含む区間、かな入力、標準以外の判定設定は既存の処理を使う。Google の学習履歴は参照しない。Native 版の予測履歴と日英の学習設定は引き続き有効。公式の設定画面、キー配列、V2 固有の文脈学習は移植していない。

公式 v1.9.1 で修正された Mozc ヘルパーのプロファイルパスはこの変換経路では使わない。辞書は Meltype.Core.dll と同じ場所から開く。

## ビルド

1. Git、Python 3、.NET 10 SDK を用意してルートで `python tools/NativeDictionary/build.py` を実行する。native/mozc/MOZC_COMMIT と UT_DICTIONARIES で指定したデータから native/dictionary/meltype.dic を作る。生成物は Git 管理外。
2. `dotnet build src/Meltype.Tests -c Release` を実行する。配布用ビルドでは MELTYPE_DIC で生成済み辞書を指定することもできる。
3. 配布用 DLL をビルドした後、tools/native-ime/Test-NativeEngine.ps1 で候補と TSF 文書への確定・取り消しを確認する。辞書と Mozc、Mozc-UT のライセンス通知を配布物に含める。
