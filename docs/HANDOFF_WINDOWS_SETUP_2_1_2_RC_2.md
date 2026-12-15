# 家の PC で引き継ぐ Windows IME セットアップ

対象は AoneSenbongi/Meltype の Windows x64 向け Fork。検証済みの候補は [2.1.2-rc.2](https://github.com/AoneSenbongi/Meltype/releases/tag/native-google-2.1.2-rc.2)。配布バイナリの対応ソースはタグと Setup.exe 内の `corresponding-source.zip` にある。

## 起きたこと

- 2.1.1 は同梱 llama-server が VC++ DLL を読み込めず、モデル起動時に終了コード `0xC0000135`。Native broker も連鎖して終了した。
- rc.1 は VC++ / OpenMP の DLL 5本をモデルの隣に同梱した。クリーン導入では Google の MSI のインストール後、`GoogleIMEJaConverter.exe` を直接起動したところ `0xC0000409` で終了。変換サービスを待つセットアップも失敗した。
- rc.2 は Windows のサインイン時に Google が使う `GoogleIMEJaBroker.exe --mode=prelaunch_processes` から起動する。Setup と Meltype のサインイン時の自動起動で同じ処理を使う。

## このラップトップで確認したこと

Google 日本語入力、Meltype、共有の VC++ x64 が未導入の状態から rc.2 の Setup.exe を実行。Google 日本語入力 3.35.6350.0 の導入、Meltype の broker とモデルの起動、モデルの `/health` 応答、Meltype の変換クライアントで `にほんご` → `日本語` を確認した。モデルは5本とも同梱フォルダーから DLL を読み込み、共有の VC++ x64 ランタイムは未導入のまま。rc.2 導入後の再サインイン、他の PC と Windows 10 は未検証。

## 家の PC で確認・再ビルドする場合

1. プレリリースの Setup.exe と SHA-256 を確認して通常実行する。Google が未導入の場合はネット接続が必要。Windows の管理者確認を承認する。
2. 入力欄で日本語変換を試す。次にサインアウト・サインインして、Meltype が自動起動することを確認する。
3. 問題があればインストール先の `experimental-build/setup-error-*.txt` と `native-broker-errors.txt`、サインイン時は `%LOCALAPPDATA%\MeltypeNativeGoogle\startup-errors.txt` を確認する。Google 側のクラッシュは Windows の Application ログに出る。
4. 再ビルドは [rc.1 のビルド手順](RELEASE_2_1_2_RC_1.md#次の-pc-で再ビルドする場合) と同じ。版番号を更新したら `Test-NativeVersion.ps1`、セットアップ変更後は `Test-NativeInstaller.ps1` を実行する。
