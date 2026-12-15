# Meltype Native Google 2.1.2-rc.1

Windows 10 / 11 x64 向けのセットアップ候補です。Google 日本語入力が未導入の場合、Setup.exe が Google 公式の MSI をネット経由で取得し、署名と SHA-256 を検証してインストールします。Windows の管理者確認を承認してください。

- 同梱のモデルが使う Microsoft Visual C++ / OpenMP DLL をモデル実行ファイルの隣に配置します。Visual C++ 再頒布可能パッケージを別途インストールする必要はありません。
- 更新時は旧モデルを停止してから配布用ファイルを同期し、内容が同じファイルの上書きを省きます。
- セットアップが IME の登録や起動に失敗した場合は、終了コードと `experimental-build/setup-error-*.txt` を確認してください。

## 次の PC で再ビルドする場合

`tools/native-ime/Build-TransferPackage.ps1` に `-Runtime`、`-ModelAssets`、`-RuntimeDllRoot` を渡します。`-RuntimeDllRoot` は Microsoft 署名付きの再配布用 x64 CRT および OpenMP DLL 5本が入ったディレクトリです。生成した ZIP を `Build-NativeInstaller.ps1` の `-TransferZip` に渡し、`-Compiler` で Inno Setup の ISCC.exe を指定します。

確認する項目は、Google 日本語入力と Visual C++ 再頒布可能パッケージが未導入の状態からの起動、既存版からの更新、モデルのヘルスチェック、DLL 5本の読み込み元です。
