# Nazuna の変換診断

トレイメニューの「ログ / 判定理由...」を開き、「Nazunaの変換診断」を押すと、直近300件の診断を表示する。

記録には時刻、状態、文節の読み、Nazuna適用前と適用後の候補順を含む。確定時には表示候補順と実際に確定した文節も記録する。応答なし、応答があっても順位変更なし、キャッシュ結果の適用も区別する。TSFのプライベート欄では記録しない。Meltypeキーボード側の診断記録は既定で無効。

診断データは `%LOCALAPPDATA%\Meltype\nazuna-diagnostics.jsonl`（ポータブル版 Meltype 共存時は `%LOCALAPPDATA%\Programs\Meltype\data\nazuna-diagnostics.jsonl`、`MELTYPE_DATA_DIR` 指定時はその配下）に保存する。このファイルには読みと候補の文字列が含まれるため、共有前に内容を確認する。診断画面からコピーと記録の消去ができる。
