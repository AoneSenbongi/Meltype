# 現在の状態

## 目的と対象

Windows Native Google版を改善し、1.0.2を通常Releaseとして公開する。本家には新しいIssueで紹介する。この文書はPC版だけを扱い、Android版は`E:/Prog/Meltype/Android/source/docs/CURRENT_STATE.md`に記録する。新しいチャットへ移さず、このチャットで開発を続ける。

## 検証済みの実装と決定

TSFの未確定文字を入力先へ表示し、Google日本語入力と日英判別・ライブ変換・候補選択を連携する。辞書・学習履歴は導入先のGoogleのものを使う。管理画面、通知領域の停止・辞書操作、サインイン時の自動起動を提供する。Google本体や辞書は改造・同梱しない。

秘密入力欄の保護をPIN・プライベート入力に拡張した。最初のパイプ作成で既存の同名サーバーを拒否し、送信前にサーバーのユーザーと整合性レベルを確認する。lnkiai氏の参考実装への出典をコードとREADMEへ記載した。同じユーザーの通常権限の悪意あるプロセスまで判別するものではない。

DLLの更新では別の保存先へ配置して管理者確認付きで登録先を切り替える。確認の取消時は旧版を保持する。公開版の番号はユーザーの指定で1.0.2とし、本家の取り込み元1.0.1とは区別する。

## 完了・進行中・残作業

このPCのDLL更新・起動・自動起動設定は確認済み。管理者確認を取り消した初回は旧版へ戻り、承認した再試行では更新が成功した。試行時の内部表記1.0.1.1は公開せず、導入状態と管理画面・資料を1.0.2に統一済み。

ソース・ビルド・配布物は`E:/Prog/Meltype/Windows`、参考Forkは`E:/Prog/Meltype/Reference`へ移動済み。導入済みIMEの登録先は元のCドライブの作業フォルダーに残し、稼働中のDLLは移動しない。Androidは専用リポジトリへソースを公開済みで、APKの移転を進行中。

1.0.2の通常Releaseと本家への新規Issue投稿は完了した。配布先は`https://github.com/AoneSenbongi/Meltype/releases/tag/native-google-1.0.2`、紹介Issueは`https://github.com/yksr-melt/Meltype/issues/84`。対応ソースは`bbfe6b2`。ZIPのSHA-256は`A23D29BC3280BB3AA54ED25F90A353A08A8E11E2E718131DF4E89247D791CFF1`で、GitHubのdigestとも一致する。

PC版READMEへ管理画面の画像を埋め込んだ。AndroidのREADMEにも4画面を表示し、専用Releaseへの移転は完了した。今後の未完了課題はWindows検索対応とAndroid実機検証。状態資料はこのチャットで更新しながら開発を続ける。

## 文脈補助 (Nazuna / Zenzai)

Google日本語入力の主変換はそのままに、設定「変換の補助」で端末内のモデルによる補助を選べるようにした。既定はNazuna。補助は変換キーを押したときに最大50msだけ待ち、間に合わない・失敗する・Meltype.exeが動いていないときは主変換の結果のままにする。NazunaはGoogleが返した候補を文脈で並べ替え、Zenzaiは読みと左文脈から変換して読みが一致する文節だけを差し替える。

モデルはMeltype.exeに1つだけ読み込み、TSFとMeltypeキーボードは名前付きパイプ (`Meltype.ContextAssist.<SID>`) で問い合わせる。Nazunaはllama.cppの共有ライブラリを、Zenzaiはllama-serverを別プロセスで使う。同梱物は`native/nazuna/Get-Nazuna.ps1`と`native/zenzai/Get-Zenzai.ps1`で取得し、`Build-Package.ps1`が`app/nazuna`と`app/zenzai`へ入れる。取得していない場合は警告を出し、主変換だけで動く。TSFはいまは前後の文脈を取得していないため、Nazunaは候補と表記スタイルだけで並べ替え、Zenzaiは読みだけで変換する。前後の文脈を使うのはMeltypeキーボード側になる。

単体試験 (Core 184件・本体 209件) とTSFのコンパイル確認、Releaseビルドは通過した。実Nazunaモデルでの並べ替えと、実Zenzaiモデルでのllama-server起動・応答も確認した。Nazuna/Zenzai同梱のテストZIP (214.7MB、`app/nazuna`・`app/zenzai`、`System.Net.*`を含む) を作成し、自己診断もすべてOKだった。2026年12月8日にこのパソコンへ適用した。TSFの登録DLL (`MeltypeNative64-v3.dll`) は変更せず、`C:\Program Files\MeltypeNativeGoogle`配下のパッケージ内の`Meltype.Core.dll`・`Meltype.dll`とブローカー3ファイル (`NativeBroker.cs`・`ContextAssistClient.cs`・`ContextAssistConverter.cs`) を新ビルドに差し替え、常駐Meltype.exeも新ビルドへ入れ替えた。`Host-NativeBroker.ps1`はブローカー3ファイルをまとめてコンパイルするようになり、`Start-NativeIme.ps1`は常駐を停止せず並行起動させるようになった。ブローカーの起動と両パイプ (`Meltype.NativeComposition.<SID>` と `Meltype.ContextAssist.<SID>`) の存在は確認済み。実入力での候補の並べ替えと、Meltype.exe停止時のフォールバックはユーザーの実機確認待ち。旧ファイルはパッケージ内に`.bak-20261208`として退避した。適用後、常駐の自動更新 (1.7.1) が新ビルド常駐を旧ビルドに戻したため、`AutoUpdate` を無効化した。あわせて、常駐側の `InputMode` に `Tsf` が無いため `config.json` の `Mode: Tsf` が読み込めず既定値にフォールバックする問題があり、`Mode` を `AutoSwitch` に変更した (TSF の変換はブローカーが担当するため常駐の `Mode` は補助に影響しない)。句読点はカンマとピリオドを独立に選べるよう拡張し、ブローカーが `input-preferences.json` を読むようにした (設定は「，。」)。候補ポップアップは選択変更時に再描画を要求するよう修正した (位置・サイズが変わらない選択変更では `SetWindowPos` だけでは再描画されないため)。Core テスト185件は通過し、TSF DLL のビルドも成功した。その後、新 `Meltype.Core.dll` と `NativeBroker.cs` をパッケージへコピーしてブローカーを再起動し、TSF DLL を再登録した (HKCU 側は `MeltypeNative64-v4.dll`)。既存アプリは再起動するまで旧 DLL を読み込むため、ポップアップの動作確認にはアプリ再起動が必要。カギカッコ変換 (`SquareBrackets`) と丸括弧変換 (`FullWidthParentheses`) を設定で切り替えられるようにし、パッケージへ反映した (設定は「，。」、両方とも有効)。括弧補完 (カーソル制御) は見送ることにした。候補ポップアップのハイライトが動かない問題は、選択変更時に再描画を要求していなかったことが原因で修正済み (アプリの完全な再起動後に動作確認)。一時デバッグログは除去済み。

## 検証日・方法と制限

2026年10月7日、既存198件のテスト、TSF文書とGoogle接続、秘密入力欄・通信先確認、同名パイプ拒否、管理画面、自動起動と常駐メニューの試験が通過した。更新後もDLL→起動中の変換サービス→Google→TSF文書の試験と管理画面の試験を実行し、通過した。配布ZIPの必須ファイル、対応ソースのコミット、ペイロードのハッシュと個人データの除外を確認した。

Windows検索で日本語を入力できない報告は未解決。通常Releaseの対象はWindows 10／11 x64デスクトップアプリ。AppContainer・ストアアプリ・32ビット・ARM64・署名必須の入力先は対象外。全アプリでの実機確認や第三者のセキュリティ監査は未実施。詳細は`NATIVE_RELEASE.md`と`SECURITY.md`を参照する。
