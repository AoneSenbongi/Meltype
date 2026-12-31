# Google変換を使うNative版

このForkはWindowsのTSF入力サービスと常駐Brokerを追加する。Meltypeの日英判定とライブ変換を使い、未確定文字は元の入力欄へ表示する。候補選択中だけ白い候補画面を出す。Google日本語入力本体は別途インストールする。

日本語の句読点は全角の「，」「．」。英語区間の記号と、未確定文字内の数値の小数点・桁区切りは半角を維持する。ローマ字入力の区切りで`zh → ←`、`zj → ↓`、`zk → ↑`、`zl → →`を使える。英単語の途中の`zl`などは置き換えない。英数へ手動切替した場合は直接入力する。

## ビルドと起動

別のPCへ配布する2.0.0では、`Build-TransferPackage.ps1 -Runtime <pwsh.exe> -ModelAssets <モデルとruntimeの保存先>`でWindows x64用ZIPを作る。固定ハッシュのzenzモデル・CPU runtimeとライセンスを含め、個人の設定・学習履歴・インストール先のパス・Windowsアカウント情報は含めない。このZIPを`Build-NativeInstaller.ps1 -TransferZip <ZIP> -Compiler <ISCC.exe>`へ渡してSetup.exeを作る。受け取る人はGoogle日本語入力を別途導入し、SetupからIMEとモデルを一緒にインストールする。モデル資産の出典と固定ハッシュ、配置と検証はdocs/BUNDLED_ZENZ.mdを参照する。

管理画面は`Meltype-Settings.exe`で開く。インストール、起動、停止、更新、単語登録、辞書管理を操作できる。詳しくは[管理画面の説明](NATIVE_GUI.md)を参照。停止すると通常のGoogle日本語入力に戻す。Windowsへのサインイン後は入力サービスとトレイの管理画面を非表示で起動する。句読点設定と学習設定はGoogle側で別途設定する。

起動時はBrokerの準備を最大60秒待つ。起動済みなら再起動せず有効化する。起動失敗時は通常のGoogleへ戻し、この起動操作で開始したプロセスを終了する。画面には`native-broker-errors.txt`と`native-broker-output.txt`の末尾を表示する。従来の約4秒の待機では、初回のコンパイルに時間がかかるPCで正常な起動を拒否していた。

必要な環境はWindows 10/11の64ビット、インストール済みGoogle日本語入力、MinGW-w64のg++、Roslynと.NET参照アセンブリ、Windows Formsを含むPowerShellランタイム。この試作はCodexの同梱PowerShellランタイムとw64devkitで検証した。通常のPowerShell 5.1だけではビルドできない。Googleの変換サービスを一度起動しておく。

旧TIPのビルドと変換補助の配布準備にはMSVCが必要です。開発者コマンドプロンプトで設定した `VCINSTALLDIR`（Visual Studio の `VC` フォルダー）を優先し、未設定なら `vswhere.exe` で検索します。旧TIPではWindows SDKと `Auxiliary\Build\vcvarsall.bat`、変換補助では `dumpbin.exe` とx64の再頒布用ランタイムを使います。

文脈補助 (Nazuna / Zenzai) も使う場合は、ビルド前に`native\nazuna\Get-Nazuna.ps1`と`native\zenzai\Get-Zenzai.ps1`を実行する。llama.cpp・モデル・Visual C++のランタイムを`native\<名前>\bin`へ置くと、Native試作の`tools\native-ime\Build-Package.ps1`が常駐の読み込む`experimental-build\nazuna`と`experimental-build\nzenzai`へ入れる。取得していない場合は警告だけを出し、Googleの変換だけで動く。管理画面の「変換補助」で「なし」（初期設定）、Zenzai、Nazuna から選ぶ。通常版の配布ZIPを作るルートの`Build-Package.ps1`は、`app\nazuna`と`app\zenzai`へ入れる。

1. リポジトリのルートで次を実行する。パスは自分の環境に合わせる。

   ```powershell
   .\tools\native-ime\Build-Package.ps1 -Runtime 'C:\runtime\powershell\pwsh.exe' -Compiler 'C:\w64devkit\bin\g++.exe'
   ```

2. `Install-NativeIme.cmd`を管理者として実行する。設定と学習データを`backups`へ退避してから、この試作IMEを登録する。
3. 管理者画面を閉じ、`Start-NativeIme.cmd`を通常権限で実行する。従来のMeltype常駐を停止し、Native版を有効にする。
4. 通常のGoogleプロファイルと従来のMeltype常駐へ戻す場合は`Stop-NativeIme.cmd`を通常権限で実行する。
5. 登録を削除する場合は`Uninstall-NativeIme.cmd`を管理者として実行する。続けて通常権限で`Start-Meltype.cmd`を実行すると従来版を起動できる。

インストール時にサインイン後の自動起動を設定する。導入済みの場合は`Enable-NativeAutoStart.cmd`で有効にし、`Disable-NativeAutoStart.cmd`で解除する。起動時のコンソールは非表示。アンインストール時も自動起動を解除する。

Google本体の句読点も合わせる場合は、Google日本語入力のプロパティで句読点を「，．」に設定する。Native版の起動スクリプトはGoogleの個人設定を自動変更しない。

## 検証範囲

全角句読点・矢印入力の回帰テスト、既存の入力テスト82件、実際のWindows TSF文書を使う未確定文字・確定・取消の試験が通った。Native DLLのキー処理、Broker、Google変換エンジン、TSF文書を接続した試験も通った。試験中はGoogleへの学習を無効にした。

管理者による登録と通常権限での有効化は実機で成功した。ブラウザー等のフォント・改行・候補配置は使用するアプリで確認する。32ビットアプリとストアアプリは未検証。Native版は前後の確定文字の取得とMeltype独自の永続学習をまだ接続していない。Googleの既存辞書・学習履歴と、通常起動時の確定学習はGoogleエンジンを使う。

入力文字はネットワークへ送らない。Googleへの接続は公開Mozcスキーマを参考にした非公開IPCであり、Googleの更新で接続できなくなる可能性がある。Googleの配布バイナリ・システム辞書・個人の学習履歴はこのForkに含めない。

## 変換ブローカーの自動復旧

標準の起動処理は、変換ブローカーが異常終了したときに5秒後に再起動する。再起動は連続3回までとし、5分間動作すると回数をリセットする。初回起動時の失敗は従来どおり起動元に通知する。正常終了、管理画面からの停止、更新、アンインストールでは再起動しない。再起動中に入力方式を切り替えない。

監視はWindowsのユーザーとセッションごとに行う。起動と終了の時刻、プロセスID、終了コードを experimental-build/native-broker-recovery.log に記録する。入力内容は記録しない。上限に達したら、管理画面から再度起動する。

## 再インストール時の常駐アプリ

同じWindowsセッションでNative版とユーザー領域の Meltype.exe を併用している場合は、再インストールや更新でその常駐プロセスを停止しない。起動していない常駐アプリを新たに起動しない。従来版から初めてNative版に切り替える場合は従来どおり常駐を停止する。

## 空の丸括弧

日本語入力で丸括弧を全角にする設定でも、空の丸括弧は確定時に半角の () にする。中身がある場合は全角のままにする。括弧内へカーソルを移動する設定は従来どおり適用する。

### 英語と日本語の文脈判定

ライブ変換と誤入力補正が有効で、直前に文脈がある場合、小文字の英単語としても日本語の読みとしても成立する入力をNazuna選択時は常駐アプリのNazunaで比較する。判定が直前の言語と合わない場合はローカルのZenzでも比較する。モデルには英字と日本語の候補だけを許し、直前の言語と一致しない判定や時間切れでは元の表示を維持する。言語の明示指定とユーザー辞書を優先し、Spaceによる候補選択は維持する。ローマ字の誤入力を補正した場合は、変換の別候補も比較する。

英語判定のモデル応答は120ミリ秒で打ち切る。Google変換では直近に検証したパイプ名を優先し、接続ごとにセッションとサーバーを検証する。

同版の再インストール時は、管理画面が使用するruntime配下のファイルをSHA-256で比較し、内容が一致するファイルを上書きしない。

### 助数詞の前の数字

「二／回まで／実行していいよ」のように文節が分かれていても、助詞の判定より先に数量を判定し、「2回まで実行していいよ」を優先する。階を上がる文脈では「2階まで上がる」とする。元の候補は残し、明示的な辞書登録と学習を優先する。追加のモデル推論は行わない。

## 更新時の実行環境

Setup から更新するときは、新しいブローカーの起動と自動起動設定の前に、起動先をその版の runtime/pwsh.exe に切り替える。更新に失敗した場合は、旧版の起動先を復元してから自動起動を設定し直す。実行環境を同梱しない開発用の更新では既存の起動先を維持する。
