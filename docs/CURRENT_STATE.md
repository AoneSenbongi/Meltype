# 現在の状態

## Windows版 2.2.0（2026-12-31、PC適用済み・公開保留）

[Core V2](NATIVE_CORE_V2.md) を第三の変換エンジンとして追加した。公式 v1.9.1 を含む 4ddbcdcc5 のエンジンを使用。旧 Windows 作業フォルダーの差分は別ブランチの 2d9289072 に保存した。

.NET 10 Release ビルド、Core 625件、配布用 Native 17件、Google 19件、Microsoft と V2 の TSF 文書テスト、V2 の隔離ブローカーでの学習停止と再開、設定保存、更新検査が通過。日本語を含むパスで変換を確認。モデル同梱Setupを作成し、ZIP内967件、対応ソース819件、マニフェスト27件を照合。Defender検査で脅威なし。d103575e2 は push 済み。既存の .NET 10 で .NET 11 用 DLL を読み込めず、初回の更新は自動復旧した。実機では2.2.0同梱の実行環境に切り替えて再適用し、登録とCore V2の稼働、ブローカー経由で「日本語」「今日はgoogleで検索」を確認。通常アプリの入力欄は未検証。更新時の起動先切替と失敗時の復元を修正し、隔離試験4件が通過。本人の指定で0時の予約は削除済み。GitHub下書き505289828は修正前のため公開禁止。修正版の配布物と公開時刻は改めて確認する。

## Windows版 2.1.3 の公開と検証（2026-12-25）

[2.1.3](https://github.com/AoneSenbongi/Meltype/releases/tag/native-google-2.1.3) を正式版として公開した。タグは `native-google-2.1.3`、対象は `5ef01b7d`。公開後に再取得した Setup と SHA-256 ファイルは配布前のものと一致した。タグと同梱ソースの全637ファイルを照合し、テキストの改行コード以外に差がないことを確認した。

Setup、配布フォルダー、転送用 ZIP を Microsoft Defender で検査し、いずれも脅威の検出はなかった。更新機能は 2.1.2 と 2.1.3-rc.9 に 2.1.3 を案内し、2.1.3 では更新を案内しない。

Windows 10 x64 で .NET 10 の Release ビルドは警告・エラーともに0件。Core 625件、Windows固有の57件、配布用DLLのTSF入力テスト15件が通過した。ローカルではクリップボードを使う2件を除外した。実モデルでNazunaの候補順位とZenzaiの変換、ブローカーの異常終了後の再起動、更新失敗時の復旧を確認した。

MSVC 19.44 と Windows SDK 10.0.26100.0 をユーザー用に配置し、VCINSTALLDIR から参照した。旧TIPのx64・x86ビルドと、dumpbin による変換補助の依存関係検査に合格した。常駐側のNazuna・Zenzaiのランタイム3件は2.1.2と同じ。別プロセスで動くローマ字補正用のzenzはVisual C++のDLL 5件を同梱し、実際に5件を読み込んで推論することを確認した。管理画面のUTF-8 BOMを復元し、Windows PowerShell 5.1でも構文エラーがないことを確認した。LINEとDiscordで、括弧内の文字を確定してもカーソルが外へ移動しない問題の解消は未確認。

Windows 10 x64 で 2.1.3-rc.9 から公開版へ更新した。Setup の終了コードは0で、Windows の再起動は不要だった。展開した812件、登録先の24件、Nazuna と Zenzai の関連ファイル77件を配布元と照合した。入力設定とユーザーデータの確認対象6件は内容が一致し、自動起動の設定も4項目の値が一致した。

新規プロセスで COM 経由の入力 DLL の読み込みを確認した。登録先の DLL で TSF 入力テスト15件が通過した。変換ブローカーと補正サーバーの起動を確認した。補正サーバーは同梱の Visual C++ ランタイム5件を読み込んだ。更新先のモデルで Nazuna の候補順位と Zenzai の「きょうははれ」から「今日は晴れ」への変換を確認した。

## Windows版フォークの対象範囲（2026-12-24）

55d051f7 の追跡対象702件から、Linux・macOS専用の実装、C API、テスト、CI、資料など承認済み73件を除外した。Windows向けのビルド参照を更新し、共通コアをUbuntuとmacOSでテストするCIは維持した。変更前のソースと著作権表示はGit履歴に残る（Copyright (C) 2026 Yukishiro、0924haruto12、hrmcngs、aster-void）。LICENSE、THIRD-PARTY-NOTICES.md、licenses/ は維持した。Windows用のソリューションを.NET SDK 10.0.401でReleaseビルドし、同梱コンパイラでもビルドとNazunaのテストを確認した。

## Windows版のコードレビュー（2026-12-24）

整理後の追跡対象634件を棚卸しし、変換補助、入力処理、設定画面、ビルドとテストを重点的に確認した。NazunaとZenzaiのモデル探索、配布準備、通信定義を共通化した。変換履歴の保存、モードアイコン描画、管理画面の表、ブローカーのテスト準備もそれぞれ共通化した。

Releaseビルドは警告・エラーともに0件。Coreの625件、Windows固有の選択テスト35件、辞書18種の検査に合格した。実モデルでNazunaの候補順位とZenzaiの変換を確認した。Windows版の入力DLLはGCCでビルドし、ローマ字監視などの回帰テストに合格した。配布用の検証はローカルの素材を使った。

## Windowsの変換ブローカー、文脈補正、設定画面（2026-12-24）

NativeBroker.csでキー処理と再変換、パイプの読み書きを分離した。ContextAssistConverter.csでライブ変換と確定変換の順位計算、重複リクエストの抑止、キャッシュの保存を共通化した。ライブ変換は結果を待たず、候補の反映は次回に行う。
管理画面は変更項目だけをNativeGuiCommon.ps1へ渡す。保存時に既存の設定ファイルを一度読み、未知の項目も保持する。
隔離した環境でContextAssistConverterの7件、Prerelease、UpstreamFeatures、ローカルZenzによる文脈評価の変更前後の出力が一致した。Privacy、Snippets、入力設定、管理画面の保存テストも通過。稼働版には未適用。

## Windowsの入力処理（2026-12-24）

NativeTextService.cppで選択範囲とフォーカスの取得、修飾キー判定、入力モードの同期、変換結果の反映を共通化。再変換と英字の自動判定で文字を読み取る処理を、置換前の検証と復元処理の近くに配置した。候補の再評価タイマーはApplyで一度だけ設定する。
848a93d9と整理後のDLLを隔離した環境で比較した。Prerelease、UpstreamFeatures、ModeButton、CandidateRefresh、CandidatePlacement、ローカルZenzを使う文脈評価の6種類がすべて通過し、出力も一致した。

## Windowsの括弧処理（2026-12-24）

NativeTextService.cppに括弧の追跡、文字列の確定、空のペアの置換、遅延移動をまとめた。操作仕様は維持。稼働版rc.9と整理後のDLLでTest-NativePrerelease.ps1の15件が通過し、出力が一致した。
通常のTSF経路ではPrepareExit失敗時も追跡が終了し、空の丸括弧の置換後にカーソル移動が失敗してもEnterを消費する。LINEは再起動後にrc.9を読み込んだが、確定後にカーソルが内側に残る原因は未特定。

## Chromiumの括弧内確定（2026-12-21）

rc.7で自動移動後の括弧位置が失われ、rc.8では空の閉じ括弧が余った。446776af（rc.9）で合成キーを識別し、Chromiumで空の丸括弧を選択して置換。2026-12-21にUpdate-NativeIme.ps1でこのPCに適用。登録19件のSHA-256一致、設定2件維持。ChromeがGoogle日本語入力を読み込んだためMeltypeを明示的に有効化。rc.9でcontenteditableとinputの両方で、空なら半角()の直後、かな・漢字は全角のまま閉じ括弧直後を確認。Discordの設定検索欄はrc.9読込後も次の文字が内側に入った。保存画面が重なり再検証を中断。12月24日にChatGPTプロセスでもrc.9の読み込みを確認。Release未公開。

## Windows版の括弧内確定（2026-12-20）

0324fd69の2.1.3-rc.7をこのPCに適用。Setup終了コード0、展開807件・登録19件の照合と設定2件の維持を確認。登録DLLを読み込んだWindows標準EDITで3例とも最初は（）の内側（位置1）、再度Enterで空なら()の直後（位置2）、かなと漢字は（あ）・（川）の直後（位置3）。ログは E:/m/raw2137/experimental-build/native-edit-control-result.log。2026-12-21に旧DLLの26プロセスを再確認。指定によりCodexのみ残し、ほか25件は旧プロセスの終了を確認。21件はrc.7の登録パスとSHA-256が一致。Windows検索、TailscaleのUI、Unity Editor、ytm-rsは再起動後にDLL未読込。ChromeとVRCXは当初からrc.7。各アプリでの入力は未検証。未公開。

WindowsのTSFテスト文書で空・連続Enter・かな・変換候補・カーソル移動後を確認。Coreの括弧3件、CompositionTests 285件合格。rc.6の実EDIT試験で確定後のTSF範囲が空になり、移動方向が逆になる問題を再現。標準EDITでは対象・選択位置・括弧を確認してから入力欄の選択位置を直接更新する。

括弧内へ自動移動した場合は、内側の文字をEnterで確定すると閉じ括弧の直後へ移動する。自動移動する全角丸括弧は最初の確定時には全角を保つ。空のままEnterを押した場合だけ半角の()にして改行せず外に出る。ほかの括弧は幅を変えない。通常の入力や別の入力欄のEnterは変更しない。

## SteamVR中のFork維持（2026-12-20）

385d1d8e の Windows 2.1.3-rc.5 をこのPCに適用。SteamVR連携では入力プロファイルを切り替えず、MKの再送キーをTSFで除外する。旧DLLで再現、新DLLでTSFテスト合格。開始・終了の模擬通知6回でFork維持を確認。Setup終了コード0、配置807件・登録19件のハッシュ、設定2件の維持、常駐と稼働ブローカーの「kawa→川」を確認。ログは E:/m/raw2135/experimental-build/upgrade.log。Chrome・Discord通常版・Canary・LINEを再起動し、全4アプリで読み込み済みDLLのパスとSHA-256がrc.5と一致することを確認。実際のSteamVR・HMDでの操作は未確認。未公開。

## 文節ごとの半角英字候補（2026-12-19）

英字キーで入力した文節では、元の綴りを上位5件に表示する。先頭4件と入力時の大文字・小文字を維持する。Windows CompositionTests 285件合格。6e1d4a20のWindows 2.1.3-rc.4をこのPCに適用。常駐、ブローカー2件、配置807件・登録19件のハッシュと設定2件の維持を確認。Setupログは E:/m/raw2134/experimental-build/upgrade.log。Androidは009e90cbを.previewに適用。実機の手入力は未確認。

## Windows 2.1.3-rc.3とAndroidの助数詞表記（2026-12-19）

助詞補正の前に数量を半角数字で優先。実Google変換と独立したブローカーで「2回まで実行していいよ」「2階まで上がる」「3回試す」「5人で行く」を確認。Windowsテスト687件合格。Android側はa528d6ff。A142の.previewに上書きし、APKのハッシュと既定IME維持を確認。Android実機の手入力は未確認。

Windowsは88729c2aの常駐アプリとSetupをこのPCに適用。E:/m/MeltypeNativeGoogle/2.1.3-rc.3 に展開。Setup終了コード0、常駐継続、展開807件と登録19件のハッシュ、設定2件の維持を確認。稼働中のブローカーでも上記4例と空括弧を確認。ログは D:/m213rc2-check/upgradeCount.log。Windows版は未公開。

## Windows 2.1.3-rc.2（2026-12-19、ローカル検証版）

旧版の検証時にe93d74ddのSetupを適用。E:/m/MeltypeNativeGoogle/2.1.3-rc.2 に展開。常駐アプリはa2e5d979で別途更新。配布物は D:/m213rc2/distributions、検証ログと退避は D:/m213rc2-check。GitHub公開は[2.1.3-rc.1](https://github.com/AoneSenbongi/Meltype/releases/tag/native-google-2.1.3-rc.1)まで、正式版は2.1.2。

Native起動時の旧常駐停止処理から併用中の同一セッションのMeltype.exeを除外。管理画面がAccessibility.dllを使用中に同版を再インストールすると上書きでエラー5になったため、runtimeのSHA-256が一致するファイルを再配置しない。修正後は管理画面起動中かつ/NOCLOSEAPPLICATIONSでも再試行なしで終了コード0（repair.log）。管理画面は再起動し、常駐PID 21728は継続。展開807件、登録19件、設定2件のハッシュ一致。ブローカーで ()、（日本語）、日本語と空括弧のカーソル移動を確認。

Google接続先、検証済みの生存プロセス、自セッション番号を再利用。Nazuna有効時の同一19打鍵でブローカー応答の中央値は旧版141.5ms（1回）、修正後9.5〜14.9ms（4回、76打鍵中1件は156.2ms）。画面描画は未測定。英語と日本語の曖昧な入力はNazunaとZenzで比較。実モデル単体の合成8例では初回219msで英語判定の120ms上限を超過。実入力での精度は未評価。ローマ字補正の候補も拡張。アプリの全686テスト、Setup修正後のTest-NativeInstallerが通過。

## 変換ブローカーの自動復旧

標準のStart-NativeImeから監視プロセスを起動し、変換ブローカーの異常終了時は5秒後に最大3回再起動する。5分間動作すると再試行回数をリセットする。停止と更新時は監視も停止する。文脈モデルは監視プロセスが管理する。

起動、復旧、管理画面、インストーラー、更新判定、ロールバック、版整合の7スクリプトが通過。独立した名前付きパイプと実ブローカーを使い、強制終了後の再変換、復旧中の起動と停止、同じモデルの再利用と正常終了を確認した。Windowsの入力方式切り替えはテスト用に置き換えた。別PC、新規インストール、再ログオンは未確認。

## Windows 2.1.2 正式公開（2026-12-18）

[正式版](https://github.com/AoneSenbongi/Meltype/releases/tag/native-google-2.1.2) のタグと公開時の google-native-ime は 54c89cb1。Setup と SHA-256 ファイルを公開し、GitHub の両ファイルのハッシュを照合した。Windows版テスト680件、TSFテスト14項目が通過。Setupの日本語スクリプトにUTF-8 BOMを付け、Windows PowerShellで読み込みを確認した。

2.1.2適用時の記録。旧管理先の tools と backups のジャンクションがSetupからアクセスできなかったため、管理先を E:/MovedFromC/Codex/2026-10-06/https-x-com-yksr-melt-status に変更した。更新処理を個別に実行し、同版Setupの再実行でエラーなし。登録先の19ファイル、変換「日本語」第1候補と半角カタカナ第4候補、文脈モデルの応答を確認。Setup後に常駐アプリを再起動した。新規インストール、再ログオン、SteamVR実機は未確認。

以前のブローカー停止原因は不明。登録済みブローカーを監視するこのPC専用のスクリプトは E:/prog/Meltype の Tools/fork-recovery（698fa11）で管理し、配布物には含めていない。

## Google漢字変換 2.1.2-rc.6（2026-12-17、このPCに先行適用）

半角カタカナの順位を保つCore（387f654f）を常駐アプリと変換ブローカーに適用。管理画面と起動スクリプトを更新。Program Filesの登録パッケージは変更せず、ブローカーはユーザー領域のCoreを読み込む。旧版とデータの退避先は E:/prog/Meltype/rc6-kana-20261217/backup。Test-NativeVersion、両プロセスのDLL照合、常駐変換で「にほんご」→「日本語」、半角カタカナ4位を確認。実アプリの候補画面と再ログオンは未確認。

## Google漢字変換 2.1.2-rc.5（2026-12-15）

別のWindowsセッションでもGoogle日本語入力が起動すると、MeltypeがすべてのGoogle変換サーバーへの接続を拒否していた。接続先を現在のWindowsセッションのGoogle変換プロセスに限定した。エンジンはGoogle。既存の起動タスクから修正版ブローカーを起動する。このPCでは起動時にタイムアウトした同梱文脈モデルの起動を省く。

2セッションが存在する状態で修正前に失敗を再現し、修正後はGoogle実機試験と常駐ブローカーへの「にほんご」の入力で「日本語」を確認。実際のアプリの入力欄とWindows再ログオン後は未確認。

## SteamVR 対応 2.1.2-rc.4

rc.4 は VRGODAN 上端との初期間隔を 2.5 cm から 1 cm に変更。この PC で Release ビルド、版番号と適用先ファイルの照合、Fork の TSF 起動を確認。VR 内での見え方は未確認。

SteamVR 起動中は Fork の Windows IME を選択したまま Meltype キーボードを使う。MK が取り込んだキーはフックで消費し、送り直すキーは識別子で Fork の変換対象から外す。終了時は常駐アプリの動作モードだけを戻す。ゲームでは半角/全角で入力を始める。VR の変換ボックスは Windows と同じ描画を使う。コントローラーのグリップを握り込んで移動し、離した位置を保持する。VRGODAN のパネルが表示中は、その上を基準に配置し、パネルの移動にも追従する。

rc.3 は 2026-12-11 に適用。Release ビルドと版番号照合を通過し、SteamVR 稼働中に MK へ切り替わったことをログで確認。ヘッドセット内の配置と握り込み操作は未確認。適用前バイナリとデバッグシンボルの退避先は E:/prog/Meltype/tmp/meltype-fork-before-grip-20261211-213853。

2026-12-11 にこの PC の常駐版へ適用。適用前の本体のコミットは c90f2430。埋め込みの PDB パスとコミットで google-native-ime 作業ツリーを確認し、2.1.2-rc.1 の後継 d2d4d2a3 に実装した。Release ビルド、コア 624 件、版番号の照合、配置先の自己診断とファイル照合が通過。SteamVR が停止した状態で Fork の TSF プロファイルの有効化とブローカーの接続待ちを確認。SteamVR の起動・終了、HMD 表示、グリップでの移動は実機未確認。適用前の本体、設定、起動タスクの退避先は E:/prog/Meltype/tmp/meltype-fork-before-vr-20261211-171052。

## Windows IME 2.1.2-rc.1（2026-12-11、このPCに適用済み）

- Google日本語入力とNazunaの組み合わせで「Nazunaの文節を細かくする」を選択可能。既定はオフ。Googleへの境界調整を最大4回に制限し、主変換の文字列が変わる場合は通常の区切りに戻す。
- Forkの管理画面の「Nazuna判定ログ」から、応答時間、結果コードと候補順を表示する。
- Releaseビルド、版番号、設定の保存と再読込、Google実機で「地方公共｜団体」の分割、更新後のIME起動と文脈補助パイプを確認。管理画面からの操作とNazunaによる品質の変化は未確認。

## Windows IME 2.1.1 の公開準備（2026-12-10）

- Nazuna診断に失敗理由、往復・サーバー処理時間、文節・候補数を追加した。候補順の前後と学習だけによる変更も確認できる。
- Setup単体で動作するよう、TSFブローカーに変換補助サービスを追加した。Windows IMEの管理画面で診断を開ける。文節の分割方式は現行のまま。
- LINEの起動中プロセスが旧版DLLを保持していた。LINE再起動後の候補ウィンドウは未確認。
- 公開先は AoneSenbongi/Meltype の `native-google-2.1.1`。pushは事前確認不要。GitHub Releaseは公開物の確認後に公開する。

## 現在タスク: Windowsのzenz誤字補正を2.0.0 Setupへ統合（公開準備中）

2026年10月20日、利用者から前回モデル同梱Setupの別PC導入成功の報告と、Windowsのzenz誤字検出・修正変換のSetup化・説明追記・公開の依頼を受けた。元のtypo-monitor-windowsは別チャットで進行中のため変更せず、同じ9af8545基点の13ファイルをハッシュ付きでスナップショットして配布用作業先へ取り込んだ。仕様docs/ROMAN_TYPO_MONITOR.md。既存のTXT化・図・標準モデル同梱を保持する。版番号は2.0.0、本家基準1.3.0。

小文字ローマ字の未変換英字を既存補正器で読み直し、元の表示と既存変換候補をzenzで比較する。180ms休止後、Enter/通常Spaceは最大1500ms待機する。正常英語・明示選択・URL等を保護し、古い応答・学習への逆流を防止する。対象は既存補正器が読みを作れる誤字で、文全体の自由な校正ではない。README.txtの第2機能へ短く追記し、詳細はdocs/ZENZ.txtへ分離。

配布用ソースで実モデル＋Googleの7入力、製品broker隔離通信のEnter→一度だけ確定、NativeEngine2/2・Google16/16、プライバシー、括弧・入力操作・英語文節境界・設定保存・Setup隔離契約を再検証した。相対設定と同梱モデルでも誤字表示・確定が一致し、AVX2無効時の通常変換維持を確認。証跡experimental-build/roman-release-*。PowerShell反射全体試験は644/645（既知のMozc自己起動方式による1件）で、通常SDK apphost全体試験645/645が通過。SDKビルドは0エラー・既存nullable警告5件。

残作業: 最終ソースのコミット、モデル標準同梱Setup再構築と対応ソース・17点manifest確認、非公開Drive単体EXE更新、具体的な公開内容を提示して最終確認。GitHubへはpush・タグ・公開していない。Computer Useと画面へのキー入力は行わない。前回EXEはexperimental-build/superseded-setup-before-roman-20261020へ保全した。

## 前回配布: モデル標準同梱2.0.0の別PC検証（導入成功報告を受領）

2026年10月20日、利用者の指定に従い、文節編集を中心とするREADMEへ再構成し、本家由来・独自変更・未対応を分離した。図4点＋実管理画面。Setupにzenz-v3.2-small Q5_K_M、CPU runtime、相対設定、ライセンスを標準同梱し、設定読込・パス解決・ハッシュ検証をGet-NativeVerifiedContextModelへ分離した。実装前の相対パス失敗、修正後の実推論・終了・移動後起動・不正パスと改ざん拒否・旧絶対設定・AVX2無効化、同梱元実モデル→broker→TSF試験用文書の表示・確定・取消、既存Setup契約試験が通過。配布manifest17点の全ハッシュ・ライセンス・相対設定・READMEリンク・対応ソース同梱を照合。元の6製品payloadはf9cdc5eと一致。導入済みPCの登録や入力アプリを変更していない。

対応ソース9af8545f28fdb4649e27035a93baadcae35ce9cd。Setupはdistributions/Meltype-Native-Google-2.0.0-Setup.exe、159,500,089バイト、SHA-256 44B0B5465CE7FF38B4A76B3711E6AD84FB2F01CDC807D85B8E43C368B1EF721D。ZIP配布候補は20261020-083604（891FFEC939CACD85D3AC4F40462D9CE27812A7095A0473F68635001B04079391）。Setupビルド・新アイコン全画素一致と最終ハッシュを確認。旧419c3f6のモデル未同梱EXEを使わない。

利用者の依頼でDriveの非公開フォルダーhttps://drive.google.com/drive/folders/18O-ixJFYU9BgPnJBxp54_xMIIPwVYBW_へ別PC試験用ファイル6点を配置済み。コネクターの100MB上限でEXE単体転送は413。圧縮後も158,973,453バイトのためZIPを83,886,080と75,087,373バイトの2分割にした。復元ps1/cmd、00-別PCでの確認手順.txt、Setup.sha256も同梱フォルダーへアップロードした。4ファイルを同じフォルダーへ取得してRestore-and-Install.cmdを実行すると、ZIP復元・SHA-256確認・展開・Setup確認後に起動する。Windows PowerShell 5でNoLaunchによる復元・展開・全ハッシュ一致と破損分割ファイル拒否を確認。実際のSetupインストールは未実行。Drive読戻しで6点の名前・サイズ・非公開状態を照合した。Driveメタデータではリモートchecksumが返らず、再ダウンロードしたバイトのハッシュ照合は未実施。証跡experimental-build/drive-delivery.json、drive-restore-test.log、drive-restore-corrupt-test.log、bundled-package-check.json、bundled-package-tsf.log、bundled-installer-build.log、installer-build.json。

残作業は別PCでのSetup導入と実入力結果の受領、モデル標準同梱に変更した最終公開内容の確認、GitHub google-native-imeへのpush・native-google-2.0.0タグとRelease公開。GitHubは未公開。仕様docs/BUNDLED_ZENZ.md、公開本文docs/RELEASE_2_0_0.md。

利用者がハッシュ照合の説明はREADMEに不要と指定したため、READMEから手動照合コマンドと照合機構の説明を削除した。文節編集を先頭に置く構成、本家由来・独自変更・未対応の表、zenzのSetup標準同梱、4図＋実画面は保持。追加指定により主要READMEをREADME.txtへ変更し、Markdown記法を使わない本文にした。Mac・Linuxは未対応の一行へ整理。zenzは2番目で短く紹介し、詳細をdocs/ZENZ.txtへ分離。主機能は文節編集→zenz→Google辞書連携→管理画面。図は別ファイルをパスで参照する。次回の梱包はREADME.txtと参照資料を含める。今回のREADMEのみの変更はローカルで、Drive配布済み9af8545版Setup内のREADMEにはまだ反映していない。公開用の次回梱包で反映する。

## 文脈補助 (Nazuna / Zenzai)

- Nazunaで候補を並べ替える際、半角カタカナを含む候補は元の位置に固定する。

Google日本語入力の主変換はそのままに、設定「変換の補助」で端末内のモデルによる補助を選べるようにした。既定はNazuna。補助は変換キーを押したときに最大50msだけ待ち、間に合わない・失敗する・Meltype.exeが動いていないときは主変換の結果のままにする。NazunaはGoogleが返した候補を文脈で並べ替え、Zenzaiは読みと左文脈から変換して読みが一致する文節だけを差し替える。

モデルはMeltype.exeに1つだけ読み込み、TSFとMeltypeキーボードは名前付きパイプ (`Meltype.ContextAssist.<SID>`) で問い合わせる。Nazunaはllama.cppの共有ライブラリを、Zenzaiはllama-serverを別プロセスで使う。同梱物は`native/nazuna/Get-Nazuna.ps1`と`native/zenzai/Get-Zenzai.ps1`で取得し、`Build-Package.ps1`が`app/nazuna`と`app/zenzai`へ入れる。取得していない場合は警告を出し、主変換だけで動く。TSFはいまは前後の文脈を取得していないため、Nazunaは候補と表記スタイルだけで並べ替え、Zenzaiは読みだけで変換する。前後の文脈を使うのはMeltypeキーボード側になる。

単体試験 (Core 184件・本体 209件) とTSFのコンパイル確認、Releaseビルドは通過した。実Nazunaモデルでの並べ替えと、実Zenzaiモデルでのllama-server起動・応答も確認した。Nazuna/Zenzai同梱のテストZIP (214.7MB、`app/nazuna`・`app/zenzai`、`System.Net.*`を含む) を作成し、自己診断もすべてOKだった。2026年12月8日にこのパソコンへ適用した。TSFの登録DLL (`MeltypeNative64-v3.dll`) は変更せず、`C:\Program Files\MeltypeNativeGoogle`配下のパッケージ内の`Meltype.Core.dll`・`Meltype.dll`とブローカー3ファイル (`NativeBroker.cs`・`ContextAssistClient.cs`・`ContextAssistConverter.cs`) を新ビルドに差し替え、常駐Meltype.exeも新ビルドへ入れ替えた。`Host-NativeBroker.ps1`はブローカー3ファイルをまとめてコンパイルするようになり、`Start-NativeIme.ps1`は常駐を停止せず並行起動させるようになった。ブローカーの起動と両パイプ (`Meltype.NativeComposition.<SID>` と `Meltype.ContextAssist.<SID>`) の存在は確認済み。実入力での候補の並べ替えと、Meltype.exe停止時のフォールバックはユーザーの実機確認待ち。旧ファイルはパッケージ内に`.bak-20261208`として退避した。適用後、常駐の自動更新 (1.7.1) が新ビルド常駐を旧ビルドに戻したため、`AutoUpdate` を無効化した。あわせて、常駐側の `InputMode` に `Tsf` が無いため `config.json` の `Mode: Tsf` が読み込めず既定値にフォールバックする問題があり、`Mode` を `AutoSwitch` に変更した (TSF の変換はブローカーが担当するため常駐の `Mode` は補助に影響しない)。句読点はカンマとピリオドを独立に選べるよう拡張し、ブローカーが `input-preferences.json` を読むようにした (設定は「，。」)。候補ポップアップは選択変更時に再描画を要求するよう修正した (位置・サイズが変わらない選択変更では `SetWindowPos` だけでは再描画されないため)。Core テスト185件は通過し、TSF DLL のビルドも成功した。その後、新 `Meltype.Core.dll` と `NativeBroker.cs` をパッケージへコピーしてブローカーを再起動し、TSF DLL を再登録した (HKCU 側は `MeltypeNative64-v4.dll`)。既存アプリは再起動するまで旧 DLL を読み込むため、ポップアップの動作確認にはアプリ再起動が必要。カギカッコ変換 (`SquareBrackets`) と丸括弧変換 (`FullWidthParentheses`) を設定で切り替えられるようにし、パッケージへ反映した (設定は「，。」、両方とも有効)。括弧補完 (カーソル制御) は見送ることにした。候補ポップアップのハイライトが動かない問題は、選択変更時に再描画を要求していなかったことが原因で修正済み (アプリの完全な再起動後に動作確認)。一時デバッグログは除去済み。その後、リモートの新しいコードと統合・マージし、パッケージと常駐を新しいコードへ更新した。`Mode` を `Tsf` に設定した (TSF 経由で公式機能が使える)。打鍵数記録と管理画面の動作は実機確認待ち。カギカッコ設定は ON で［］、OFF で「」になる (設定画面の表記どおり)。利用者の希望「[ ] を「」に」に合わせて `SquareBrackets=false` にした。英語状態 (確定後の直接入力) では言語判定に従って半角のままにするため、無条件に括弧を変換していた分岐を削除した。実入力での確認待ち。句読点が設定どおりにならない不具合は、`CompositionController` が設定の `Comma`/`Period` を合成テキストへ反映せず `FullWidthCommaPeriod` だけを渡していたことが原因だった。ブローカーは `FullWidthCommaPeriod=true` のため、ピリオドが設定の「。」ではなく既定の「．」になっていた。`_text.Comma`/`_text.Period` へ設定値を反映するよう修正し、回帰テストを追加した (Core 606件通過)。修正版 `Meltype.Core.dll` (SHA256 `5A3280…`) をパッケージへ差し替え (旧版は退避)、ブローカーを停止イベントで止めて再起動した (新ブローカー PID 8548、`Native broker ready`、`Meltype.NativeComposition.<SID>` と `Meltype.ContextAssist.<SID>` のパイプ2本を確認)。実入力での句読点 (，。) とカギカッコ ([ ]→「」) の確認待ち。

README.txt・ZENZ.txtと図入り資料ZIPを別PCから読めるようDriveへ追加済み。README: https://drive.google.com/file/d/166DSO0g_sKOtR_fAACLjs3zIwNUyjRZc/view 、ZENZ: https://drive.google.com/file/d/1Qk24ytD_1g6KuVpFL90FmxyzJhXuwMZL/view 、資料ZIP: https://drive.google.com/file/d/1mSEaTw4WqHAG-iKU1PdWlwwD1kl4DUft/view 。同じ利用者のGoogleアカウントで取得する非公開配置。資料ZIPはREADME.txt、docs/ZENZ.txt、4図＋実管理画面、README参照資料を含み、同梱パスを照合済み。モデル込みSetupの実行内容と既存の分割ファイルは変更していない。次回の公開用梱包でTXTをSetup内へ反映する。

## 検証日・方法と制限

利用者が単体Setup.exeを要求。Google Driveデスクトップ132.0.0.0を起動し、G:/マイドライブの既存検証フォルダーへ159,500,089バイトのEXEをコピーして元SHA-256と一致を確認したが、その後Driveオンライン一覧に単体EXEの反映を確認した。IDは1eRTKY9xp6QwU6naLKUbJyypHua1XsYMX、URLはhttps://drive.google.com/file/d/1eRTKY9xp6QwU6naLKUbJyypHua1XsYMX/view 。159,500,089バイト・親フォルダー・非公開状態・取得可能を確認。Google Driveの既存確認手順も単体EXE直接取得へ更新した。分割復元は不要。Drive反映待ち中に、単体取得用としてGitHubの非公開Release下書き418060606（https://github.com/AoneSenbongi/Meltype/releases/tag/untagged-f94f58575cc82cc24663）を作成し、同じEXEの転送を試みたが接続切断で失敗し、読み戻しで添付なしを確認した。下書きのみ残る。draft=trueで、一般公開・タグ作成・pushは行っていない。下書きのtargetは既定の公開済みブランチであり、公開時は新しいTXT対応ソースをpushしてタグ対象を確定してから更新する必要がある。

利用者がComputer Useの停止を明示したため、この作業では以後使用しない。画面操作・自動キー入力をCLIによる別手段へ置き換えない。ソース・ログ・画面を操作しないCLI試験・配布準備で進める。

専用作業先E:/prog/Meltype/Tools/release-2.0.0-1.3.0。本家v1.3.0（6310c44）と取り込み済みpre.2（21fb255）の差分から共通変換・判定・辞書と関連試験を統合した。元のcontext-evaluationの未コミット内容・インデックス・HEADを保持し、保全スナップショット4e9e3afから作業している。仕様はdocs/UPSTREAM_1_3_0.md、公開本文案はdocs/RELEASE_2_0_0.md。外部push・タグ・Release公開は未実施。公開前に具体的な内容の承認が必要。

括弧内移動は利用者の管理画面/Codexで不具合報告。試験用TSF文書だけを使った一次修正8b7cfa6と遅延修正0f4483eは実アプリで戻ってしまった。登録済みIMEと通常のWindows EDITで()→Enterを入力するNativeEditControlTest.cppを追加し、旧版の全角括弧確定後の選択2/2（外側）を自動再現した。TSFの直接選択だけでなく、確定通知後に入力欄自身の通常矢印キー処理で移動させる追加修正で選択1/1（内側）を確認した。自プロセスの前面UIスレッド・同じ文書・範囲内の空選択を確認し、修飾キー押下中は保留、他アプリへ送信しない。試験用文書は直接選択、実アプリは通常キーの経路であることを区別する。実EDITの試験はComputer Use停止指定より前に実施し、以後は画面操作を行っていない。

2026年10月19日23:05JSTに追加修正を標準更新でPC適用。NativeVersion2.0.0、BaseVersion1.3.0、package-12079ea97b524c3b9bdd67b745e87e12。23:10JSTに配置7/7・登録DLL・管理スクリプト7点、設定等3/3、backups/20261019-230513の11/11ハッシュを独立照合。broker91236は本人SID・ジョブ外・更新元終了後も稼働、model66348 health ok。導入サービスの荷台候補も通過。PIDは検証時点の値。証跡experimental-build/upstream130-applied.jsonとverificationログ。

共通・Windows回帰637/637、標準パッケージNative20/20・Google16/16・Microsoft2/2、設定保存・プライバシー・定型文が通過。今回の追加修正後も試験用TSF文書の通知・遅延・連続入力・明示移動、保護欄・学習抑止・再変換・Tab操作を確認した。実EDITの旧版失敗はexperimental-build/upstream-1.3.0/real-edit-red.log、新修正成功はreal-edit-arrow-green.log。追加回帰はbracket-arrow-contract.log、arrow-privacy.log、arrow-upstream.log。PC適用後、利用者から最新修正で括弧内移動に成功したとの報告を受領した。アプリ別の確認範囲は未特定。

新アイコンは本家タグの雪の結晶＋Mを変更せず使用。Native DLL・管理画面・トレイ、管理ランチャーとショートカット、Setupへ反映。自動／英語のモード文字は維持し、埋め込み32px画像と元ICOの全画素一致、管理画面描画を確認した。

独自Windows本体が必要とする旧APIは保持。子音略入力・文脈別日英学習など全ての本家機能をNativeへ接続したものではない。追加指定により公開Setupにもローカルzenzモデル・CPU runtime・相対設定・ライセンスを同梱する。開発用PC固有の絶対パス設定と個人の辞書・設定・履歴は実行payloadに含めない。AVX2非対応CPUではモデルを起動せずGoogle／Microsoft変換を使う。

以前のEXE/ZIP（8b7cfa6・0f4483e）はexperimental-build/upstream-1.3.0/superseded-*へ退避し公開しない。docs/RELEASE_2_0_0.mdの内容とEXE/.sha256を提示して公開承認を受ける。

## 直前完了: 管理画面内の設定統合・英語文節の境界変更（2.0.0、PC適用完了）

2026年10月19日、利用者が入力操作・計算を主画面に置き、英語誤判定の文節もShift+左右で変更できるよう依頼。未公開のため番号を2.0.0に保つとの明示指定を優先し、表示・登録・更新・インストーラーを統一。右側のスクロール領域へ設定と保存ボタンを直接配置し、独立フォームとリンクを廃止。既存の設定値は維持する。仕様docs/CONTROL_PANEL_AND_ENGLISH_BOUNDARY.md。既存の未コミット作業を保持し、外部公開なし。

LegacyGoogleConversionで英語文節の境界操作を拒否していた条件を修正。かなの読みを持つ英語文節を日本語として読み直して縮小・拡大でき、全体が自動で英語表示になった入力でもShift+左右で操作を始められる。通常フックの英語範囲選択・明示英語直接入力、移動不能時と読めない英字の保持は維持する。再現4/4、全体616/616、Native20/20、Google16/16、Microsoft2/2、実TSFと標準パッケージ、主画面の保存処理・描画が通過。

17:59JSTに標準更新でPCへ2.0.0を適用。登録先package-70995951ba9849da821c75da94f038d6の7/7ハッシュ・登録DLL、管理スクリプト7点、設定等3/3、backups/20261019-175844の退避11/11を照合。旧設定フォームはバックアップへ退避後に導入先から削除。broker72476は本人SID・ジョブ外で更新起動元71176終了後も稼働、model87380のhealth ok。導入サービスのprivate接続でcameraからの境界変更・かな表記選択・確定、荷台、計算、全角空白、英語直接入力、補助非表示を確認した。証跡experimental-build/panel-boundary-applied.json、panel-boundary-installed-english.log、control-panel-boundary/package-final.log。

追加の実モデル連携試験は初回に期待出力へ到達せず、同一条件の再試験は表示更新・確定・取消まで通過。初回原因と変更との因果は未確定で、モデル実装・時間制限は変更していない。証跡control-panel-boundary/real-model-first-details.logとreal-model-recheck-details.log。実アプリごとの手入力・複数モニターの使用感は未確認。入力アプリを開き直す必要がある。

## 直前完了: 本家pre.2の入力操作・計算候補（2.0.1-rc.8、PC適用完了）

2026年10月18日、利用者が検証後のPC導入と既存管理画面への設定項目追加を依頼。本家v1.2.2-pre.2の共通コア・辞書・関連試験を45e14f8から三者統合し、独自Google連携・文脈モデル・候補配置・rc.7の荷台候補修正を保持した。仕様と証跡はdocs/PRERELEASE_INPUT_2_0_1_RC_8.md。通常ブランチ・インデックスと他作業の変更を保持し、外部公開なし。

管理画面に「入力操作・計算の設定」を追加。計算候補は既定で有効。Esc段階取消、選択文節の取消、Enter確定、F9/F10、空白、括弧・記号、括弧内移動、Control割当、英字優先を切替可能。選択文節Fキー・Shift+Spaceの全角・英語直接入力維持・打鍵補助非表示を維持し、未指定の操作変更は既定で無効。子音略入力・文脈別の日英学習はNativeへ接続しない。設定は次の入力から反映する。

短い数値単位が変換されない本家変更の回帰を検出し、数字付き入力の長さ判定を維持して修正。括弧内移動の合成Leftが物理Enter再送になる経路は、専用アクションとTSF選択位置の移動で修正した。旧DLLを隔離した試験で失敗を確認。全体612/612、本家再現101/101、Native20/20、Microsoft2/2、Google16/16、実TSFの追加操作・26種の数値入力・既存機能・プライバシー・設定保存とGUI描画が通過。実ローカルzenzから隔離broker・実TSF文書への更新、表示どおりの確定、取消も通過。

23:40JSTに通常更新でPC適用。登録先package-b91e4d40d228486fbfc89d09fc8b4bd6の7/7ハッシュ、登録DLL、管理スクリプト8点、設定等3/3、backups/20261018-233934の退避11/11を照合。Googleユーザー辞書・Meltype設定・conversions・phrasesは不変、history.dbは稼働中に変化、Google DB3点は使用中で照合不可。broker95020は本人SID・ジョブ外で更新起動元73640終了後も稼働、model88340のhealth ok。導入brokerのprivate接続で荷台候補・計算確定・全角空白・英語直接入力・補助非表示を確認。証跡experimental-build/pre2-applied.json、pre2-installed-features.log、pre2-integration/real-model.log。入力アプリの開き直しと実アプリごとの手入力・複数モニターの使用感確認は残る。

## 直前完了: 手動でまとめた文節のGoogle候補取得（2.0.1-rc.7、PC適用完了）

2026年10月18日、「にだい」単独で「荷台」が候補に出ず、利用者が区切り変更後も選べないと報告した。実Googleで通常は「に｜だい」と分かれ、Candidates("にだい")が空になることを確認。通常分割を維持したまま、候補照会時だけ先頭文節を読み全体へ伸ばす修正を行った。辞書への固定語句追加はしていない。仕様docs/GOOGLE_SEGMENT_CANDIDATES.md。

再現試験は修正前に失敗し、修正後のGoogle関連16/16が通過。実Googleの「にだい」候補に「荷台」が含まれ、ローマ字打鍵からのShift+Right2回による区切り変更・候補選択・確定と、読みが既知の「二代に積む」の再変換からの区切り変更・後続文節保持を確認した。後続付きローマ字打鍵は既存の英語判定がinitを残すため、この検証では再変換を使って境界変更だけを確認した。標準パッケージのNative18/18、Microsoft2/2、Google16/16と変換・予測・定型文・入力機能・プライバシー試験が通過。

2026年10月18日16:39JST、標準更新で2.0.1-rc.7をPCへ適用。登録先package-d032af9241924a909cfd52428778ec2bの7/7ハッシュ、管理スクリプト6点、設定等3/3、backups/20261018-163836の退避11/11を照合した。配布対象の変更はMeltype.dllだけで残り6点は導入済みバイナリーを保持。導入brokerへの学習無効のprivate接続でnidai→Space→Shift押下→Right2回→Shift解放→荷台選択→Enter確定が通過した。broker74088は更新元68772終了後も本人SID・ジョブ外で稼働し、model75120のhealth okを確認。Googleユーザー辞書は不変、phrases.txtは1670件から1687件へ増加し既存の読みと語句の欠落0。history.dbは稼働中に変化し、Google DB3点は使用中で照合不可。証跡experimental-build/nidai-{direct,segment,red,green,google-live,package,stage,installed-after,verification}.log、nidai-applied.json。入力アプリの開き直しと実キーボードでの使用感確認は残る。外部公開なし。

## 候補欄のサイズ更新漏れ（2.0.1-rc.6、PC適用完了）

2026年10月17日、候補一覧の下側が見切れる報告を調査した。発生アプリと再現操作は不明。候補データ更新後に入力位置取得が失敗すると旧サイズが残る経路を隔離試験で確認し、利用者が修正とこのPCへの適用を依頼した。取得不能時は同じ変換中の最後の有効位置で候補欄を再計算し、候補を隠す際に位置を破棄する。有効位置がない場合は非表示。表示件数の変更は行わない。仕様docs/CANDIDATE_LAYOUT_2_0_1_RC_6.md。

再現試験は修正前にclient=30/required=220で失敗し、修正後はclient=222で通過。候補増減、打鍵表示、上下配置、取得回復、空座標、非表示後の座標破棄とフォーカス維持を確認した。標準パッケージのNative18/18、Microsoft2/2、Google15/15、実TSFの変換・予測・定型文、入力機能とプライバシー試験が通過。最終配布対象は候補表示DLLだけを変更し、変換エンジン等の残り6ファイルは導入済みバイナリーを保持した。

2026年10月17日02:54JST、標準更新と通常の管理者確認後に2.0.1-rc.6をPCへ適用した。登録先package-976491e7baed40d8958f4de27ef6d2caの7/7ハッシュ、登録DLL、主要管理スクリプト6点の一致、導入済みDLLの候補再描画・サイズ回復・配置・入力モード試験を確認。設定等3/3は不変、backups/20261017-025408の退避11/11が一致。Googleユーザー辞書は不変、phrases.txtは1409件から1412件へ増え、既存の読みと語句の欠落0。history.dbは稼働中に変化、使用中Google DB3点は照合不可。broker66204は更新元26912の終了後もジョブ外・本人SID・session1で稼働し、接続準備とmodel21452のhealth okを確認した。証跡experimental-build/candidate-layout-red.log、green.log、package.log、installed-tests.log、applied.json。入力アプリは旧DLLを保持するため開き直す必要がある。元の実アプリでの再発有無は未確認。外部公開なし。

2026年10月15日、利用者の画像で候補上部の打鍵ローマ字が不要と指定されたため、このPCのMeltype/config.jsonのShowTypedKeysをfalseに変更した。変更前はbackups/hide-typed-*へ退避。実導入brokerのprivate接続で、日本語入力を維持し、typed headerを要求しても空であることを確認した。証跡experimental-build/hide-typed-installed.log。製品バイナリーや版番号は変更していない。既存接続へ反映するには入力アプリを開き直す。

## Shift+Spaceの全角スペース（完了）

2026年10月16日、利用者の指示により未確定入力なしの日本語モードのShift+Spaceを全角スペースにした。共通コアには処理があり、NativeのIdleキー受付が除外していた。Native再現試験で修正前の失敗を確認し、Shiftが押されているSpaceのみを受付対象へ追加。通常Space、明示英語、Ctrl/Alt/Win・保護欄の既存除外、入力中の明示変換、候補選択中の前候補を保持する。関連5/5と標準パッケージ試験が通過。仕様docs/SHIFT_SPACE_2_0_1_RC_5.md。

00:39JSTに標準更新で2.0.1-rc.5をこのPCへ適用した。package-9f5c9be205f24d29976dd589d7c62596の7/7ハッシュとソースstage、登録DLLの一致、導入DLLのモード試験を確認。独立起動元62592の終了後もbroker62688（IsProcessInJob=false、session1）とmodel45300が稼働、health ok。導入brokerのprivate接続でShift+SpaceがU+3000を1文字確定し、keyupで重複しないことと英語直接入力を検証した。backups/20261016-003909の11/11退避ハッシュ、設定・入力設定・conversions.jsonの3/3ハッシュが一致。証跡experimental-build/shift-space-*。実アプリの旧DLLを置き換えるため入力アプリの開き直しが必要。実キーボードによる手入力の使用感は未確認。外部公開なし。

## 継続課題: 文脈に応じた区切り学習の方式比較

利用者は手動修正した変換区切りを文脈に応じて学習することと、多様な大量試験を明示要求した。2026年10月15日、実ローカルzenz-v3.2-smallで通常1,200件と否定・引用・話題転換など720件、候補順反転を含む3,840要求を完了した。12読み・学習48文・評価120意味文から派生した条件付き試験であり、1,920独立意味例ではない。候補表記は教師作成の2択で、Google候補生成や日常入力の正解率を測っていない。

通常の正解は履歴732/1200、zenz839/1200、併用902/1200。追加条件は360/720、409/720、405/720。追加条件では履歴適用28件中14件が誤り、併用はzenzから9改善・13悪化した。文字類似度による履歴自動適用案は見送る。製品への接続とPC適用は未実施、現在の導入版2.0.1-rc.4を維持する。

未接続のContextBoundaryMemory試作と11試験を追加。2,000回の文脈別照会、10,000回の交互修正、3,000回の並行修正・照会、最大件数、保存・再読込、破損・不正内容、保存不能、配列の防御、同一表記の別区切り、競合時の判断保留が通過。通常apphostの共通・Windows全体538/538通過、ビルドエラー0・既存nullable警告3。private欄・学習停止・取消しの既存回帰は通過したが、新しい区切り履歴との接続は未検証。次は実Googleの区切り候補生成と採用条件を決め、手動変更・確定だけの学習と保護条件を接続試験する。仕様docs/BOUNDARY_LEARNING_EXPERIMENT.md、結果docs/BOUNDARY_LEARNING_RESULTS.md、証跡experimental-build/boundary-*。

比較完了後もbroker5488/model68236の稼働を確認。実導入brokerのprivate接続で英語維持、打鍵ローマ字補助非表示、1.5倍速の即時・モデル待機後の一致が通過。証跡experimental-build/boundary-after-{direct,header,numeric}.log。稼働版・個人履歴を変更していない。

## 直前の入力サービス停止の復旧（2.0.1-rc.4維持）

再び英語しか入力できないとの報告があり、broker64812とmodel24244の両プロセス停止・health不可を確認した。通常のShell.Application起動で29116へ復旧し、利用者本人の日本語入力成功を得た。しかし復旧brokerもWindows Jobへ所属していたため、ジョブ影響を避ける独立起動へ切り替えた。標準Stop-NativeImeで旧brokerを終了後、Win32_Process.CreateにWin32_ProcessStartup（ShowWindow=0、CreateFlags=0x09000000: CREATE_BREAKAWAY_FROM_JOB|CREATE_NO_WINDOW）を渡し、導入先Start-NativeIme.ps1を同じ通常ユーザーで起動した。新broker5488はIsProcessInJob=false、利用者SID一致、対話セッション1、起動launcher69292終了後も稼働。model68236とhealth ok、実導入brokerで1.5baisoku→1.5倍速を即時・モデル待機後に確認した。証跡experimental-build/detached-recovery-*.json。バイナリー・版番号は変更していない。停止原因そのものは未確定で、ジョブ所属と因果を断定しない。今後このツール環境から常駐・更新を起動するときはShell.Applicationだけで独立性を仮定せず、このWindows側のジョブ離脱起動を使い、IsProcessInJob=falseと起動元終了後の稼働を検証する。

### 数字入力修正の適用記録

利用者は1.5baisokuが英字のままになり、先頭の1に未確定の下線が付かないと報告した。実TSFのキー受付で数字から開始できず、先頭の1はアプリへ直接入力、.以降だけが未確定になることを再現した。内部brokerへ全文を渡す試験では再現しないため、実キーの受付とアプリ側直接入力を模擬する試験を追加した。自動モードの数字キーを未確定入力の開始対象へ追加。実TSFの数字関連26例、テンキー4例、明示英語26例、日英文脈2例、数字のみのSpace候補と先頭数字の未確定状態が通過した。標準パッケージとNative18/18も通過。2026年10月15日23:03JSTに標準更新で2.0.1-rc.4を適用済み。登録先package-58472452d09347b28b4e7589bfb3f941のmanifest7/7・登録DLL・モード試験、broker64812/model24244とhealth okを確認。導入brokerでも1.5baisoku→1.5倍速、0.75bai→0.75倍、100enn→100円が打鍵直後とモデル待機後に一致し、英語直接入力とローマ字補助非表示も通過。100enは末尾nの確定を含む実TSF試験で100円へ変換し、打鍵直後表示は100ennで確認している。標準バックアップbackups/20261015-230336の11/11を照合済み。証跡experimental-build/decimal-*.log/json。実アプリは旧DLLを保持するため開き直しが必要で、人間による使用感は未確認。仕様docs/NUMERIC_START_2_0_1_RC_4.md。上下候補・Shift+左右境界・ライブ表示保持・英語直接入力・ローマ字補助非表示は維持する。

### rc.3の適用記録

利用者の明示指示により、左右は対象文節、上下は候補、Shift+左右は境界に変更する。ライブ表示保持と英語直接入力維持は継続。仕様docs/ARROW_CANDIDATES_2_0_1_RC_3.md。旧上下境界オプションを削除し、単体再現試験を変更して修正前の失敗を確認した。再現試験3/3、関連Composition213/213、Native18/18、標準パッケージと実TSFの上下候補切替・Tab・確定に通過した。2026年10月15日22:42JST、標準更新で2.0.1-rc.3をこのPCへ適用済み。登録先package-bc1eee373e9e4903aa2fcca7c422f5ffのmanifest7/7・登録DLL・モード試験、broker69592/model59864とhealth okを確認。導入brokerのprivate接続で左右移動による表示保持、Shift+左で「せんか」を「せん｜か」へ縮小、Shift+右で復元、上下で候補切替、最後に「昼マックにせんか？」へ修正する操作が全て通過。英語直接入力維持も再通過。標準バックアップbackups/20261015-224224の11/11ハッシュ一致。証跡experimental-build/arrow-candidates-*.log/json。人間による実アプリでの使用感確認は残る。

### rc.2適用の記録

利用者は「昼マックに専科？」の「専科」だけを修正したいが、選択開始で「昼マック」が再分割されることを指摘し、左右を対象移動、上下を区切り変更へ指定した。上は1文字縮小、下は1文字拡大、Space/Tabは候補切替とする。実導入brokerでモデル補正後の表示が左キーで巻き戻る現象を確認した。仕様docs/LIVE_NAVIGATION_2_0_1_RC_2.mdに従い、実際のライブ表示と境界・モデル採用表記を選択状態へ引き継ぐよう修正した。3件の失敗する再現試験を先に追加し、修正後は全体527/527、標準パッケージの実TSF上下境界・Tab候補・表示確定試験に通過。版番号2.0.1-rc.2。実モデルのTSF表示から左キーで選択へ移っても「革で靴を作る」を保持する試験に通過。標準更新により2026年10月15日22:34JSTにPCへ適用済み。登録先package-342a228c497f4c44abe607fb8db84734とmanifest7/7、導入DLLのモード試験、broker10432/model69348とhealth okを確認。実導入brokerのprivate接続でhirumakkunisennka?をモデル待機後に左で移動し、表示を維持してTabで「昼マックにせんか？」へ変更できた。Fキーは不使用。英語直接入力の隔離試験も再通過。標準バックアップbackups/20261015-223357の11/11ハッシュを照合済み。証跡experimental-build/live-navigation-*.log/json。実アプリでの人間による操作感は未確認。英語直接入力維持は継続する。

### 直前の2.0.1-rc.1適用

利用者はUSキーボードのAlt+`で英語へ切り替え、メールアドレスや打鍵文字列をそのまま入力したいと指定した。このPCのDirectModeAutoDetectをfalseへ変更し、実導入brokerの隔離private接続でローマ字・空白・メールアドレスが直接通過し、日本語変換を開始しないことを確認した。自動モードの日英判定は維持する。文節選択中のF6/F10が全体へ作用する不具合を再現試験で確認後、F6〜F10を選択文節だけへ適用するよう修正した。仕様docs/INPUT_CORRECTION_2_0_1.md。版番号を2.0.1-rc.1へ更新し、標準パッケージ試験、全体回帰524/524、実TSFの選択文節F6/F10・確定試験が通過した。標準更新により2.0.1-rc.1をPCへ適用済み。登録先package-24a0388834324a59850cd6ee2411e132のmanifest7/7、登録DLLとモード試験、導入brokerへのprivate接続で英語直接入力と文節F6/F10、broker64152/model18748の稼働とhealth okを確認した。バックアップbackups/20261015-221935の11/11ハッシュ一致。ユーザー辞書・config.json・conversions.json等6点は不変、history.db・phrases.txtは変更あり、Google DB3点は使用中で照合不可。証跡experimental-build/input-correction-*.log/json。USキーボードの物理Alt+`操作そのものの手入力は未確認。外部公開はしない。

### 適用後の入力不能と復旧

利用者から英語しか入力できないと報告があり、実確認では旧broker59844とモデル66984が共に停止、pipe未準備、health接続不可だった。登録と状態JSONは残っていたため、前回の起動直後の稼働確認だけでは常駐継続の確認として不十分だった。作業用出力取得プロセスを停止したこととの関係が疑われるが、終了原因そのものは未確定。

Windows shellのShellExecuteから導入先Start-NativeIme.ps1を通常ユーザーで起動し直した。新broker55292・モデル54336、endpoint http://127.0.0.1:58667/health のokとpipe準備を複数の独立した呼出しで確認した。brokerが現在のツールjobのメンバーでないことをQueryInformationJobObjectで確認した。現在のPID・portは再起動で変わる。Test-InstalledNativeInput.ps1は実導入brokerへのprivateな独立接続でnihongoを日本語へ変換し、Esc取消まで通過。辞書学習や他アプリへの文字挿入は行わない。証跡はexperimental-build/context-2.0.0-recovery-input.log。

復旧後、利用者本人から「日本語を入力できる」と確認を得た。製品バイナリーの変更や再登録・再インストールは行っていない。今後は常駐プロセスを起動したツールのラッパーを安易に停止せず、起動元の終了後にも稼働と実入力を確認する。

2026年10月15日、通常の更新手順によりNativeVersion2.0.0・BaseVersion1.2.1を適用した。登録先はC:/Program Files/MeltypeNativeGoogle/package-894db90c003f4502b230b8f6000b5fef。登録DLL、manifestと7/7ファイル、同パッケージ指定のbroker59844、安定配置モデルのserver66984、loopback health ok、broker接続準備、Native日本語active profileを独立して確認した。実登録DLLの入力モードとアイコン試験も通過。導入済み管理画面ソースの版は2.0.0で、旧Windows作業場所の管理画面を閉じて導入先へ切替起動した。入力アプリの再起動後の人間による使用感は未検証。

backups/20261015-180025の11ファイルが退避SHA256と11/11一致。ユーザー辞書・Meltype設定・変換履歴ファイル・入力設定・キーボード設定の一致を確認。Google history.dbとsegment.db、phrases.txtは変更あり。予測履歴は既存1143キーの欠落0、新規8、既存1のメタデータ更新を確認し、Google変更DBの内容一致は未検証。旧パッケージを保持している。詳細と証跡はdocs/DEPLOY_2_0_0.md、experimental-build/context-2.0.0-*.json。

2026年10月15日、利用者が従来版と区別してこのPCへ適用するよう依頼し、版番号2.0.0を明示指定した。導入中の1.1.2-rc.2を実登録とstateで確認済み。NativeVersion・GUI・インストーラー設定を2.0.0へ統一し、BaseVersion1.2.1を維持した。モデル資産はE:/prog/Meltype/models/zenz-v3.2-small、保護パッケージのcontext-model.jsonにハッシュを記載。brokerが必要時にloopbackサーバーを起動し、終了時に停止する。実入力のモデルログは保存しない。lifecycle試験が通過した。

Build-Package.ps1が全工程を通過し、payload7ファイルとmanifestを照合した。辞書・入力設定の追加退避先はbackups/context-2.0.0-preferences-20261015-180002。適用準備情報はexperimental-build/context-2.0.0-prepared.json。標準Update-NativeIme.ps1を1回実行した。更新子プロセス終了後に出力取得ラッパーだけが残ったため、子プロセスがいないことを確認して取得処理のみ停止した。標準出力は0 bytesで、成功は上記の実状態照合で確認した。公開は行っていない。

## 文節単位の長文対応（実装・検証済み）

利用者の「実装してみよう」により、controllerをClauseContextEvaluationへ切替えた。全文生成と100文字制限をcontroller経路から除き、短い対象文節（読み・候補64文字以内、候補5個）だけを出力する。左256・右128文字、180ms待機、世代全体1500ms。完了済みの複数箇所の補正を一括反映し、期限切れなら未処理分は保持する。入力・文脈変更・手動選択・確定・取消で古い結果を破棄する。英語・保護区間は固定。旧ContextEvaluationは先行実験用APIとして残した。

experimental-build/context-clauses-20261015-172939で101段階・106実モデル要求を確認し、例外0、80/100/101/200/400文字は各6/8正解。100文字の待機込み中央値311ms（変更前774ms）、400文字232ms。2箇所補正は200/400文字で成功したが50/80/100文字では失敗。analyze_clause_results.pyで全ログ・ID・候補からの合成・短い要求・文脈幅を照合した。共通Windows518/518、文節状態機械6/6、長文controller含む5/5が通過。実Google7入力と実TSF文書の待機中更新・Enter・Escはcontext-clause-native-20261015-173240で通過した。短文でも橋をわたる→はしをわたるの表記悪化が観測され、候補選択の品質は未解決。

実Google147/377文字の試験では、GoogleImeConverter自体の100文字上限で全体がひらがなへ戻る問題を発見した。全体512文字までを100文字以内の窓で処理し、中間窓の最後の文節を次へ残す変更を行った。全窓で2秒期限を共有、1MB応答上限、読み一致、セッション破棄を維持し、Google学習要求は従来どおり100文字上限。再現テストは先に失敗を確認しており、共通Windows最終521/521、期限共有変更後のGoogle15/15が通過した。既存nullable警告3件。最終直接変換でも147/377文字が33/84文節へ分かれ、読みの欠落なし、約162/282msを確認した（context-clause-google-long-final.json）。

実Googleとcontrollerの長文打鍵はexperimental-build/context-clause-native-20261015-174404で両方とも川で靴を作る→革で靴を作るへ補正し、表示どおり確定した。入力終了後待機は約1730/1764ms。多文節では1500msの予算に収まった先頭側だけが評価される。打鍵再生全体の入力処理は約10.9/66.7秒で、Google候補の同期取得等による長文応答性は未解決。実TSF文書の待機中更新・Enter・Escも同実行で再通過した。詳細と制限はdocs/CONTEXT_CLAUSE_RESULTS.md。PC適用・公開は行っていない。

## 変更前の長文測定（完了）

2026年10月15日、利用者の「長い文章になったとき」「やってみよう」を受け、製品上限を変えず長文テストを追加した。実行先experimental-build/context-length-20261015-163834、詳細docs/CONTEXT_LENGTH_RESULTS.md。8意味例の入力20/50/80/100/101/200/400文字、左文脈距離、正解の組合せが候補にない条件、上限を通さない診断の計123段階を実zenz/CPUで実行した。通常経路75評価は例外0・候補内応答75、80/100文字は各6/8正解（基準4/8、改善3・悪化1）、100文字応答中央値580ms・待機込み774ms。101文字から要求0。100文字上限を通さない200/250文字は各8/8が1500msで期限切れ、400文字は候補256文字上限で送信前棄却。serverは異常終了していない。左文脈の手掛かりは後ろに128文字を挟むと送信範囲外になり、正解4/8。モデル判断だけでなく入力・候補・出力範囲の設計が制限になっている。

ContextLengthTestsの4試験が通過し、実controller代役試験では100文字で採用した接頭部は101文字でも保持され、新規評価だけが止まり、表示どおり確定された。長文実験は手作業候補・共通ひらがな埋め草を使い、段階ごとに新しい評価状態機械を作るため、実アプリの表示の揺れは未測定。analyze_length_results.pyでケースログとresults全行、123件、ID・文字数・候補内採用・境界を照合しsummary.jsonへ保存した。次の設計候補は前後文脈を参照して対象文節だけを出力する方式で未実装。製品実装・PC適用・公開は今回変更していない。

## 1000件の継続評価（完了）

2026年10月15日、利用者の完了報告を受けてlong-context-20261015-162621のterminal.json・samples.jsonl・environment.jsonを確認した。1000件+評価専用40件=1040要求、112.1秒、要求失敗0件、保存省略0件でcompleted。ケースログから方式別正解・悪化数を再計算し、集計と一致した。追加履歴なし812/1000、全確定496/1000、明示修正769/1000、文脈完全一致812/1000（履歴使用0）。評価専用40例は明示修正方式が37→35→34→30、全確定は37→20→20→20、他2方式は37のまま。重み固定の外部履歴比較であり、LLMの追加訓練による過学習や日常精度を測った結果ではない。HTTP中央値101.5ms、p95 154.7ms。約2分のバッチで、長時間実アプリ利用の検証は未実施。詳細と限界はdocs/CONTEXT_EVALUATION_RESULTS.mdの冒頭に保存した。次の設計候補は手動修正を文脈付き参考情報としてLLMへ渡す方式で、未実装。追加実験・PC適用・公開はしていない。

2026年10月15日16:26JST、利用者の異常終了報告を受けて修正し、1000件を最初から起動し直した。利用者の運用指定は「GUIに表示、完了は利用者がチャットへ知らせる」。完了を待つポーリングや通知用automationは作成せず、利用者から連絡が来たら結果を読む。

完了した実行先はE:/prog/Meltype/Tools/context-evaluation/experimental-build/long-context-20261015-162621。最新実行先の参照はexperimental-build/long-context-latest.json。GUI2656、worker16536、実験runner1776は起動時のPIDで、今後操作する場合は同一実行か確認する。GUIの可視状態とウィンドウ名、評価用モデル要求30件、要求失敗0件を起動時に確認し、その後は利用者の報告まで待機した。

long-context-20261015-124211は805件で停止した。801件目のGitHub接頭部からHttpRequestExceptionが5回連続し、前回修正した進捗保存の失敗は0件だった。同じ入力1件だけでもserverが終了コード3221226505で異常終了することを再現した。候補共通の固定ASCII接頭部をpromptの出力開始位置へ事前入力し、残りだけをgrammarで生成、応答へ接頭部を復元する修正を行った。runtime内部の終了原因は未特定。801〜1000件目の実モデル200要求は修正後に失敗0件、候補内出力200件、接頭部保持200件だった。証跡はexperimental-build/mixed-prefix-reproのoriginal-repro.jsonとfixed-results.json。先に追加した再現試験の失敗を確認後に修正し、関連29試験が通過した。workerはserver終了状態と終了コードをenvironment.jsonへ記録し、要求失敗の例外詳細をsamplesへ残す。途中・末尾を含むすべての英字混在ケースを保証したものではない。旧実行の結果は保持している。

前回long-context-20261015-122059は193件目で進捗JSONのFile.MoveがUnauthorizedAccessExceptionとなり停止した。モデル要求233件は失敗0件。元のsamples.jsonlとresults.jsonを保持している。削除共有なしでstatus.jsonを開くreaderとの競合をテストで再現し、進捗保存の短い再試行・更新省略、最終結果用terminal.json、GUIの最終結果優先読込を追加した。エラー表示のPowerShell変数展開も修正し、workerが保存済みの診断情報を消さないようにした。

コーパスは20組の同音異義語×2語義×5文脈×5変種=1000件。別に40例を評価専用として保持する。意味例は200件で、1000独立語義ではない。4方式が同じ生モデル出力を共有し、処理0/100/300/1000件時点で評価用40例を比較する。模擬修正25%、取消27イベント。重みは固定で、変化するのは方式別のメモリ上の履歴だけ。実IME・Google辞書・既存履歴は今回使わず、従来の26例の結果も上書きしない。

新規ファイルはtools/context-eval/generate_long_cases.py、long-cases.json、long-cases-manifest.json、Start-LongContextExperiment.ps1、Invoke-LongContextWorker.ps1、Show-LongContextProgress.ps1、src/Meltype.Core.Tests/ContextLongRun.csとTests。コーパスSHA256は600221373f4c06ac179e1c4b65178806b4457b9846c643b508827504706ea8b5。修正後の継続評価4試験が通過し、進捗ファイルのロック中の完走・別readerが繰り返し開く条件でテスト用1000件の完走・最終結果保存を確認した。GUIは古いfailed状態よりterminal.jsonのcompletedを優先する実画面試験が通過した。証跡はexperimental-build/long-run-lock-regression.logとlong-gui-terminal-test。初回作成時の関連26試験も通過済み。

再開時は実行先のterminal.json、results.json、status.jsonの順で状態を読み、samples.jsonl、environment.jsonも確認する。statusがcompleted/completed_with_errors/cancelled/failedかを区別し、件数と要求失敗を確認してから報告する。まだrunningの場合はプロセスと更新時刻を確認する。進捗JSONの保存省略数はprogressWriteSkipsに記録する。GUIは結果フォルダーを開くボタンと停止要求ボタンを持ち、閉じても実行は続く。GUIを再表示する場合はbundled PowerShellの-STAでShow-LongContextProgress.ps1へ同じRunDirectoryを渡す。モデルサーバーはworkerが終了時に自分のプロセスだけ停止する。

## 文脈評価の試作と初回比較

2026年10月15日、利用者の「実装してみよう」「学習パターンを作って比較したい」に対応し、E:/prog/Meltype/Tools/context-evaluationで実装した。分岐元はTools/1.1.1-sourceの5438d7a。Git worktreeで分離し、分岐元のファイル・インデックス、PC適用版、公開物は変更していない。この作業場所は実験用で、分岐元の更新候補を再適用する場所ではない。

未確定の読み全体と前後文脈をローカルzenzへ渡し、既存候補の中から文章全体として選ぶ。英語・数字・記号は保持する。180msの待機後に非同期評価し、期限は1500ms。新しい入力・取消・確定・手動候補選択後の古い結果は破棄する。表示中の補正は、対応する読みと基準文字列の前方一致が保たれる範囲で入力中の子音にも維持する。自動補正結果を新しい予測履歴へ保存しない。既存の手動変換の学習方法は変更していない。

Native brokerは`MELTYPE_CONTEXT_ENDPOINT`を明示した場合だけ有効。LLM要求は別タスクで処理し、Native DLLは待機中だけ40ms間隔で結果を回収する。現在のTSFフォーカスと入力欄保護を確認し、同じ未確定範囲へ更新する。通常は無効。PCへの適用・インストーラー作成・外部公開は未実施。

学習実験はモデル重みの追加訓練ではなく、隔離したメモリ上の4種類の履歴適用方式を比較する。学習用10イベントと別文脈の評価26例、20周を使用。合成候補による対照実験と、実Google候補での7入力の再生を分けている。仕様・再実行手順はdocs/CONTEXT_EVALUATION.md。個人の実入力や普段の辞書・履歴を実験へ使っていない。

検証済み: 共通・Windows503/503、既存品質1337/1337。新規9試験には古い結果・期限切れ・候補外出力・記号保護・手動選択・入力中子音の表示保持・確定値・余分な同期エンジン呼出し防止・文脈をまたぐ履歴の影響を含む。Native DLLのC++ビルド、実TSF文書の待機中補正・Enter確定・Esc取消・COM解放が通過。既存の入力モード、直接入力判定、再変換、Tab、private欄の学習抑止と通常欄への復帰も通過。証跡はexperimental-build/context-*、native-context-evaluation.log、native-upstream-features.log。

残作業・制限: 実アプリの使用感、長時間入力、複数アプリ同時入力、GPUは未検証。既存候補に無い表記、新しい文節区切り、複数文節を同時変更する候補は生成しない。Nativeの入力欄の外側の右文脈は未取得。C++の記号全角化など、既存の日英区間判定由来の表記は今回直さず、モデルがそれ以上変えないようにした。文脈別学習は完全一致のみで、今回の別文脈評価では再利用0件のため学習効果は未検証。次は実験例を増やし、改善・悪化の内訳から候補生成範囲と採用条件を調整する。

## 分岐元の更新候補と適用状態

本家mainの9a25e7cから45e14f8までの26コミットをWindows Native版へ取り込み、候補1.1.2-rc.3の検証と配布物構築を完了した。PC適用はWindowsの管理者確認が取り消されたため未完了。旧1.1.2-rc.2へ復旧済み。本家ReleaseとBaseVersionは1.2.1。取り込み仕様と進行状況はdocs/UPSTREAM_45E14F8.md。外部公開は今回の内容への確認待ち。

直前の候補1.1.2-rc.2は、利用者が依頼した直接入力のローマ字判定・選択範囲再変換・Tab変換を実装し、2026年10月15日の利用者の指示によりPCへ適用済み。この3機能と辞書・設定を保持する。Androidは対象外。

2026年10月15日、45e14f8までの取り込みを実装し、共通・Windows494/494、品質1337/1337、Native18/18、Google13/13、Microsoft2/2が通過した。独自TSFのprivate欄の入力と学習抑止、通常欄の学習再開、password/PIN保護、打鍵ローマ字の候補上部表示を追加した。直接入力判定・再変換・Tab変換、候補配置、予測・定型文、検索AppContainer入力、通信32枠、設定、管理画面、更新失敗時の復旧とインストーラー試験も通過した。

対応ソースadf81c7ce23ca4bbb92042f2fa60d3967f0dfefeからセットアップEXEと.sha256を構築・照合した。EXEはdistributions/Meltype-Native-Google-1.1.2-rc.3-Setup.exe、SHA256は6F09BA2522C5C4B262C63C4254E0AC2E0B65CA7A277C05A051CED802BED5AFDC。製品・ファイル番号、配置対象6ファイルとmanifest、同梱主要ソース18点を確認した。ソースは改行コードを正規化して比較した。証跡はexperimental-build/upstream-45e14f8-*。

2026年10月15日09:18JST、標準Update-NativeIme.ps1を1回実行した。辞書・設定11ファイルをbackups/20261015-091837へ退避し、退避ハッシュ11/11一致を確認した。入力設定はbackups/upstream-45e14f8-preferences-20261015-091835に追加退避し、退避・現在値のハッシュ一致を確認した。09:19JSTにconsent.exeのPID70440が通常の管理者確認待ちだったが、その後Windowsが「この操作はユーザーによって取り消されました」と返した。実行セッションは66649。エージェントによる確認回避・プロセス強制停止・取消・再実行は行っていない。

標準アップデータは旧1.1.2-rc.2へ復旧した。旧package-69e97bf1f2f540a5a662ac944ca585a1の6/6ファイルとmanifest、登録DLLの一致、旧パッケージを指定したbrokerの稼働と接続準備、導入済みDLLの入力モードと本家ロゴ、Native日本語プロファイル有効を確認した。入力設定と辞書・設定8ファイルはハッシュ一致、変化は0ファイル。使用中Google DB3ファイルは照合不可。バックアップ11/11は一致した。今回候補のPC適用と適用後検証は未完了。証跡はexperimental-build/upstream-45e14f8-apply.log、apply-status.json、recovered-active-profile.log。再適用は利用者の指示後に行う。

専用ソース作業場所はE:/prog/Meltype/Tools/1.1.1-source、開始コミットは正式1.1.1の86a8ff96b0ce5103f7be8b59fa866d66f488b958。E:/prog/Meltype/Windowsの未コミット作業を編集・取り込んでいない。Android、Mac、Linuxの製品実装は変更していない。別作業の青丸入力モード素材は未取り込み。

## 実装と決定

共通コア・辞書・Windows・本家TIP・関連試験と資料を三者統合した。Google／Microsoft切替、自動／英語表示、本家ロゴ、候補配置、Google辞書・履歴、Windows検索、句読点、学習停止、定型文を正式版ソースから保持した。独自TSFと本家TIPは別実装として扱う。Google従来変換の英語文節保護を維持して本家の境界変更条件を統合した。詳細はdocs/UPSTREAM_9A25E7C.mdとdocs/RELEASE_1_1_2_RC_1.md。

## 2026年10月14日の検証

通常.NET apphostの共通・Windows489/489、品質1337/1337、Native18/18、Google13/13、Microsoft2/2通過。Native DLL、入力モードと本家ロゴ、候補配置・再描画、実TSF文書の変換28更新・予測16更新・定型文11更新×2、管理画面、句読点・学習停止、更新候補・インストーラー・更新失敗時復旧、Windows10/11検索SID、AppContainerからGoogleまでの入力、通信32枠を検証した。証跡はexperimental-build/upstream-9a25e7c-*。

初回のPowerShell反射ランナーではMozc自己起動試験だけ実行方式の相違で失敗した。通常.NET apphostでは全件通過。通常.NETビルドに試験コードの既存nullable警告が3件ある。

## PC適用と配布物

2026年10月14日に稼働登録を確認した。利用者の再適用指示と通常の管理者確認後、NativeVersionは1.1.2-rc.1、BaseVersionは1.2.1、登録パッケージはC:/Program Files/MeltypeNativeGoogle/package-226335951b214906becfbfa57598476a。稼働管理先はC:/Users/AoneSenbongi/Documents/Codex/2026-10-06/https-x-com-yksr-melt-status。

候補1.1.2-rc.1の配布EXEを作成・検証した。対応ソースはd0803f552970855c023d7ec0f94102eea3fc0347。EXEはdistributions/Meltype-Native-Google-1.1.2-rc.1-Setup.exe、SHA256は185E8BF3A03337BAB98BA130CBA94D00377B4B03E4E33C808B2D0C826165746F。EXEの製品/ファイル番号、管理対象6ファイル、同梱主要ソース、ハッシュを照合した。証跡はexperimental-build/upstream-9a25e7c-verified.json。公開済み1.1.1の配布物・タグ・Releaseは変更していない。

2026年10月14日の初回適用は管理者確認の取消で旧版へ復旧した。利用者の明示的な再適用指示を受け、15:36JSTにUpdate-NativeIme.ps1を一度再実行し、通常の管理者確認後に適用が完了した。管理者確認の回避は行っていない。

再適用前バックアップはbackups/20261014-153655、入力設定の追加退避はbackups/upstream-9a25e7c-retry-input-preferences。登録版1.1.2-rc.1、配置6/6ファイルとmanifest、管理スクリプト5/5の一致を確認した。新packageを指定したbrokerプロセスと接続準備、導入済みDLLの入力モード試験を確認し、TSFのGetActiveProfileでNativeの日本語プロファイルが有効なことも確認した。

入力設定は不変。データ11ファイル中7ファイルのハッシュは一致し、phrases.txtは976行から977行へ1行追加、既存行の削除は0。boundary.db・cform.db・segment.dbは使用中で照合不可。バックアップ11/11ファイルのハッシュは一致した。証跡はexperimental-build/upstream-9a25e7c-retry-apply.log、retry-applied.json、retry-check.log、retry-active-profile.log、retry-phrases.json。

候補はローカルのビルド、配布物検証、PC適用と適用後確認まで完了した。外部公開は今回の具体的な内容への確認待ち。入力アプリは新しいDLLを読むため開き直す必要がある。

## 既知の制限と残作業

2026年10月14日、3機能の独自TSF移植と管理画面の2設定を実装した。仕様はdocs/NATIVE_UPSTREAM_FEATURES.md。旧brokerの直接入力打鍵の不具合を隔離試験で再現し、実装後は直接入力の即時表示・キャレット移動・アプリの変換拒否時の文字保持・日本語復帰・英語維持・タスクバー同期、かな／漢字／ローマ字の再変換・Enter確定・Esc復元、Tab変換開始・候補切替・無効設定・空入力での通過・保護欄を実TSF文書で検証した。

通常apphostの共通・Windows489/489、品質1337/1337、Native18/18、Google13/13、Microsoft2/2が通過した。Google/Microsoftの変換、予測16更新、定型文各11更新、入力モード、候補配置、設定保持、管理画面描画とインストーラー隔離試験も通過。dotnetからDLLを直接実行する形式ではMozc自己起動試験1件が失敗し、通常apphostで全件を再検証した。試験がEnvironment.ProcessPathをヘルパーとして起動するためで、製品変更は不要。通常ビルドの既存nullable警告は3件。証跡はexperimental-build/native-upstream-package.log、native-upstream-apphost-tests.log、native-upstream-quality.log、native-upstream-features.log、native-upstream-panel.png。

セットアップEXEを作成済み。distributions/Meltype-Native-Google-1.1.2-rc.2-Setup.exe、SHA256は447EF10B129E1CB2DFCE1C7693C9A9675C36A787D634F7F734C0917B21ECD089。対応ソースは019f81f7ec1cdf02b92447ce55444a5b0c5b2262。製品番号1.1.2-rc.2・ファイル番号1.1.2.0、同梱主要ソース12ファイル、管理対象6ファイル、manifestとSHA256を照合した。証跡はexperimental-build/native-upstream-verified.json。外部公開は未実施。

2026年10月15日、利用者の適用指示と通常の管理者確認後、Update-NativeIme.ps1で1.1.2-rc.2を適用した。登録先はC:/Program Files/MeltypeNativeGoogle/package-69e97bf1f2f540a5a662ac944ca585a1。管理対象6/6ファイル、主要管理スクリプト6/6、入力設定のハッシュ一致、新パッケージを指定したbrokerの接続準備とプロセス、導入済みDLLの入力モード、Native日本語プロファイル有効状態を確認した。証跡はexperimental-build/native-upstream-apply.log、native-upstream-applied.json、native-upstream-active-profile.log。

バックアップはbackups/20261015-073913の11ファイルで、退避ハッシュ11/11が一致した。適用前後で7ファイルは一致し、Googleのhistory.dbは変化した。使用中のboundary.db・cform.db・segment.dbは照合不可。ユーザー辞書、Meltypeのconfig.json・conversions.json・phrases.txtは一致した。入力設定の追加退避はbackups/native-features-preferences-20261015-073910。実アプリの新機能の手入力確認は残る。入力アプリを開き直して新しいDLLを読み込む必要がある。

実アプリでの手入力、複数モニター、テーマ切替、32ビットアプリは未確認。Microsoft辞書への学習書き込みは未対応。直接入力の自動復帰にはTSFから文字位置を取得できる入力欄が必要で、取得できない場合は直接入力を維持する。漢字再変換にはMicrosoft IMEの逆変換を使い、読みを取得できない場合は文字を変更しない。配布物にはMozcヘルパーを含めない。PC適用時は辞書・設定をバックアップし、登録、配置manifest、broker接続準備、辞書・設定の保持を確認する。管理者確認の取消・適用失敗・検証失敗を適用済みと扱わない。

## 2026-12-08 打鍵数と学習データの一本化 (2bafeea1)

- 公式版の打鍵数機能を Fork へ移植した (コミット `2bafeea1`、push 済み)。`Meltype.Core.Input.KeyCounter` (公式版と同じ `keycount.json` の形)、設定 `KeyCount` (Off/Count/CountAndDiscord)、常駐アプリのフックで数え (TSF モードでも物理キーを数える。一時停止中・アプリ別 OFF・パスワード欄・ほかのソフトが送ったキーは数えない)、30 秒毎と終了時に保存。トレイに「打鍵数...」メニューを追加し、合計・今日・日ごと・キーごと・時刻ごとのグラフ、typect 取り込み、0 に戻す機能を持つ画面 `KeyCountForm` を作った。Core テスト 612/612 通過 (新規 KeyCounterTests 6 件含む)。Discord 表示は未対応 (CountAndDiscord でも数えるだけ)。
- 学習データの保存先を常駐アプリのデータフォルダー (`%LOCALAPPDATA%\Programs\Meltype\data`、ポータブル版) に一本化した。従来はブローカーだけ `%LOCALAPPDATA%\Meltype` を使っており、公式設定アプリ・常駐・ブローカーで学習した語が分かれていた。ブローカーは起動時に `MELTYPE_DATA_DIR` を受け取ってそちらを使う (`native/tsf/NativeBroker.cs` + `tools/native-ime/Host-NativeBroker.ps1`、リポジトリ側とワークスペース側の両方を更新)。
- 既存データは統合して `data\` へ移した (退避 `.bak-unify-20261208` 付き): `conversions.json` 28 件 (読みごとに最新 Used を採用)、`phrases.txt` 3075 行 (回数は合算)、`keycount.json` 合計 108,607 (= 旧 106,087 + 本日 2,520)、`model.json` と `segment-boundaries.json` をコピー。旧 `%LOCALAPPDATA%\Meltype` 側は残したまま (今後は使われない)。
- 実機反映済み: 常駐 `Meltype.exe/dll/Core` (Core SHA256 `980E48D2…`) を `Programs\Meltype` へ、ブローカー用に Core と `NativeBroker.cs` をパッケージへ差し替え (管理者コピー、ハッシュ一致)。ブローカーと常駐を再起動し、パイプ 2 本・有効化 `0x00000000` を確認。`keycount.json` の旧項目 (Enabled/DiscordPresence) は移行されて消えたことを確認。起動直後に再接続由来のエラーが 1 秒だけ出た (継続なし)。
- 確認待ち: 実入力で打鍵数が増えること、トレイ「打鍵数...」が開くこと、候補を選び直した学習が `data\conversions.json` に入ること (公式設定アプリの「学習した語」と同じファイル)。

## 2026-12-08 Discord 連携の移植 (c0b43a1f)

- 公式版の Discord Rich Presence (`DiscordPresence`) を移植した (コミット `c0b43a1f`、push 済み、Core テスト 620/620)。設定「打鍵数」が「数えて Discord に出す」(CountAndDiscord) のときに、20 秒毎に Discord のローカル IPC (`discord-ipc-0`〜9、同じ Windows ユーザーのパイプのみ) へ接続してステータスを送る。表示は「今日 N 打」「合計 N 打・直近1分の打鍵数/分」と起動からの経過時間、ボタン「Meltype」。打った文字そのものは送らない。表示先のアカウントは選ばず、そのパイプを持つ (= ログイン中の) Discord デスクトップクライアントのプロフィールに出る。Client ID は公式版と同じ `1567084278423093311`。
- 実機反映済み: 常駐アプリ (`Programs\Meltype`) のみ差し替え (退避 `Meltype-backup-discord-20261208`)、ブローカーとパッケージは据え置き。再起動後ログに「Discord につながりました」を確認。打鍵数も継続して増加 (108,607 → 108,865)。プロフィールへの表示は Discord 側の目視確認待ち。

## 2026-12-09 Nazuna が効かなかった根本原因と変換の重さ対策

- 補助 (Nazuna/Zenzai) が効いていなかった原因は 3 つ重なっていた。(1) クライアントとサーバーの両方で、非同期パイプへの `ReadTimeout`/`WriteTimeout` 設定自体が例外になり、常に応答なしで Google の順序に戻っていた。(2) 応答を読み切った後の送信側 `BinaryWriter` 破棄で例外になり、成功した結果まで null になっていた。(3) 50ms の応答制限に対して沈静化待ち 60ms ＋推論時間が間に合わず、キャッシュ命中時しか効かなかった。修正コミット: `e6da57ca` (同期評価と制限 150ms)、`f8862e54` (サーバーのタイムアウト設定削除)、`fc8b04f8`/`d8e3a286` (クライアントを非同期読み取り方式に)、`5704c191` (破棄例外の修正)、`8c94d426` (接続リトライを作り直し方式に)。
- Nazuna の評価は全候補を 1 回の decode にまとめた (コミット `26681eff` の一部と後続)。`llama_get_logits_ith` は logits 順位ではなくバッチ内位置で引く仕様に合わせて対応付けを修正した。実測 (ウォーム): 候補 3〜4 件で 48〜85ms、候補 8 件で約 153ms (この場合は制限超過で Google 順に落とし、結果はキャッシュされる)。順序は従来方式と一致する (例: お財布の＋かわ → 革が先頭)。
- 変換が重く感じる主因は、打鍵ごとのライブ変換でも補助の応答をそのまま待っていたこと (TSF ブローカーでは同期呼び出しのため)。ライブ変換中だけ制限を 60ms に区切るようにし、確定変換では 150ms まで待つ (コミット `2bf5bd12`)。補助自体はライブ中も効く。混雑時・期限超過時の打ち切りも入れた (`4cf08716`)。本家 (公式キーボード) は変換をバックグラウンドワーカー (沈静化＋遅いとき休止) で行うため、打鍵側が止まらない構造になっている。
- 管理画面の「状態を確認できません」は、登録 DLL 名の許可リストが旧版のみで現行版 (`MeltypeNative64-v7.dll`) を弾いて例外になっていたため。許可を `MeltypeNative64*.dll` に広げ、インストール場所もレジストリの InstallRoot から取るよう修正した (コミット `4e2b0880`)。起動中の管理画面は開き直しが必要。
- 管理画面の補助選択は `input-preferences.json` だけを書き、常駐側の `config.json` と不整合だった (サーバーは config.json を見る)。管理画面が両方へ書くよう直し、常駐の再起動も行うようにした (ワークスペース側スクリプトのみ、リポジトリには同名の古いコピーが残る)。現在は両方とも Zenzai に同期済み。Zenzai の初回応答は約 122ms で制限内に収まらず Google のまま、2 回目以降はキャッシュで高速に応答した。
- 実機反映済み: 常駐 (`Programs\Meltype`) とパッケージ (Core/Client/Converter/Broker) へ配置し、パイプ 2 本と有効化を確認。実クライアントでの連続呼び出しが全て並べ替え結果を返すことを確認した。打鍵感の最終確認は利用者の実入力待ち。

## 2026-12-09 Nazuna/Zenzai の公式方式への寄せ直し

- Nazuna の評価を公式推奨の Shared-Prefix 方式にした (コミット `9330a659`)。prefix を 1 回だけ評価し、候補ごとに KV を切り落として続きだけを評価する。候補ごとの複写 (`llama_memory_seq_cp`) は同梱 llama.cpp で assert になるため使わず、`llama_memory_seq_rm` で候補分だけを落とす方式にした。実測 (ウォーム): 候補 4 件 43ms、3 件 38ms、8 件 118ms、財布ケース 45ms。並び順は従来方式と一致する。まとめ評価に失敗したときは従来の候補ごとの評価に落とす。
- 文脈の受け渡しを公式仕様に寄せた。左文脈は最大 64 文字 (従来 10 文字)、右文脈 (最大 24 文字) を `IKanjiConverter` の新メソッドで渡せるようにし、ブローカー側はそれを補助へそのまま渡す。先頭・末尾の英語の断片は文脈として残さないよう切り落とす (従来も末尾 1 文字の日本語判定で通していたため、10 文字の尻尾に英語の単語が混ざることはあった)。
- ライブ変換中は補助の計算を裏で行い、結果をキャッシュして次の表示と確定変換で効かせる方式にした (打鍵を止めない)。確定変換でライブのスナップショットを再利用するのは、ライブ側に制限を付けていない場合だけに限った。Zenzai でも同じ経路になる。
- モデル種別は実測により据え置きにした。`nazuna-xsmall-q8_0` も測ったが、この環境では速度差はほぼ無く (8 候補ではむしろ遅い場面もあった)、双方向判定の精度は small が上だったため `small-q8_0` のままにした。
- 管理画面の補助選択を常駐の `config.json` にも同期し、書き換え時に常駐を再起動まで行うようにした (ワークスペース側スクリプト)。現在は管理画面の選択どおり Zenzai に同期済みで、パイプ経由の応答 (初回 23ms、2 回目 3ms、生成結果あり) を確認した。実入力での打鍵感は利用者確認待ち。

## 2026-12-09 長い文で重くなる問題への対策

- 長い文ほど重くなる要因は、文節ごとにスコア計算が積み上がること (語彙全体を走査する LogProb が支配的)、文脈付き/無しの二重の補助呼び出し、期限超過後もサーバー側の生成が続くことだった。対策: LogProb を float の Exp で計算し、トークナイズ前と文節ループで期限切れを打ち切り、文脈なしでも直近 2 秒の結果を文節列が一致すれば使い回す (コミット `a398f26e`)。実測 (Nazuna 側、ウォーム): 候補 8 件 91ms。
- 追加レビュー: `NazunaConverter` の LogProb が各トークンで語彙全体の logits を managed 配列へコピーしていたため、llama.cpp のポインターを直接走査する形へ変更。既存の 91ms は変更前の実測で、新しい時間は未計測。破棄中にバックグラウンド推論が残るとネイティブ context/model と競合するため、破棄を推論ロックの後ろに直列化した。コミット `3def34fb` は GitHub `google-native-ime` へ push 済み。ユーザー領域と Program Files の `Meltype.Core.dll` を適用し、manifest の SHA256 も一致確認。バックアップ: `E:\MeltypeInstallBackups\nazuna-20261209-215222`。常駐 Meltype と NativeBroker を再起動し、Nazuna 設定、両パイプ、ブローカーの learning=True を確認。SDK `10.0.401` の Release ビルドは警告0・エラー0。テスト、変更後の速度計測、実入力での候補順は未確認。
- クライアントの残り時間をプロトコルでサーバーに伝え、ライブ中の短い制限がサーバー側の生成にも効くようにした (コミット `6d823e68`)。これで切れたあとの無駄な生成が止まる。
- Zenzai の複数文節の実測: 初回は制限内に収まらず Google のまま (約 170ms)、2 回目は生成結果ありで約 155ms。確定変換で毎回この待ちが乗るため、Zenzai の体感は依然重め。ライブ中は裏で計算してキャッシュが効く経路になっている。

## 2026-12-09 統合学習 (Google/Nazuna/Zenzai/Meltype)

- 選び直した確定変換を 1 か所で記録し、全経路に効かせるようにした (コミット `d6644c9b`、`f3959ef5`、`ca98abf5`)。コントローラの学習時に読み・選んだ語・候補・左右文脈を `ConversionLearned` コールバックで通知し、ブローカーと通常キーボードの両方が `assist-learning.jsonl` (データフォルダー) に追記する。従来の `conversions.json` (Meltype側) と予測学習はそのまま併用する。
- Google日本語入力への学習は、補助ラッパー (`ContextAssistConverter`) が `ILearningConverter` を透過するよう修正した (従来はラッパー経由で届かなかった)。Google側の設定で学習が停止しているときは効かない仕様のまま。
- Nazunaへの反映: サーバーが記録を読み、文脈一致の選び直しを先頭へ、読みだけの繰り返しを先頭/1つ上へ寄せる。モデルが制限内に間に合わなくても学習だけは効かせる。
- Zenzaiへの反映: 生成結果より学習済みの選び直しを優先する。生成に失敗しても学習だけは効かせる。モデル自体の再学習 (プロファイル等への投入) はしていない。
- 実機で確認: 学習エントリを 1 件だけ入れてパイプで問い合わせた際、学習どおり候補が先頭になった (検証後にエントリは除去済み)。実入力での学習の蓄積は利用者確認待ち。

## 2026-12-09 Nazuna 変換診断と 2.1.0-rc.1

- `ContextAssistConverter` に診断記録 (`NazunaDiagnostics`) を追加し、変換ごとの Nazuna 応答有無・順位変更前後・キャッシュ適用・確定時の選択を `nazuna-diagnostics.jsonl` へ記録できるようにした。TSF のプライベート欄 (`host.Private`) では記録しない。詳細は [NAZUNA_DIAGNOSTICS.md](NAZUNA_DIAGNOSTICS.md)。
- 「ログ / 判定理由...」(`LogForm`) に「Nazunaの変換診断」ボタン (`NazunaDiagnosticsForm`) を追加。
- 開発版 `2.1.0-rc.1` として配布対象 (`Build-Package.ps1` / `NativeGuiCommon.ps1` 等) に `ContextAssistConverter.cs` の整合チェックを含めた。実機ではポータブル版 Meltype 共存時の `data\nazuna-diagnostics.jsonl` に「Nazunaの順位計算完了（次回変換で適用）」等の実記録を確認済み。
# 2026-12-10 Nazuna原因・応答時間診断（実装完了・未適用）

- 依頼: Nazunaが候補を並べ替えなかった原因を特定できるようにし、診断画面で応答時間を確認する。LINEの候補ポップアップ不調はDLLの読み込み状態を確認する。Nazuna向けに文節を短くする案は、計測根拠を得てから判断する。
- 実機確認: LINE PID 28616 (開始 2026-12-07 20:02:21) が `C:\Program Files\MeltypeNativeGoogle\package-b28d577a393e4727a96b5106b2d86f98\MeltypeNative64-v2.dll` を保持。更新登録済みのDLLに切り替わっていない。LINEの再起動後に再確認が必要。
- 実装: 文脈補助パイプをプロトコル v2 にし、接続・応答の失敗コード、往復時間、サーバー時間、対象文節/候補数、処理/変更数を診断画面へ表示する。文節分割ロジックは未変更。
- 検証: Meltype Releaseビルド成功 (警告0/エラー0)。テストプロジェクトのビルド成功 (既存nullable警告5件)。テスト実行なし。実機への適用とNazunaログの実測、LINE再起動後のポップアップは未確認。
