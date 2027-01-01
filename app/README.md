# Tsuzuri

個人利用の Windows 用ランチャーです。[CORE_IMPLEMENTATION.md](../CORE_IMPLEMENTATION.md) に従い、起動前に Dropbox とセーブを同期し、ゲーム終了後に変更をアップロードします。C# / .NET 10 / WPF を使い、実行時の外部 NuGet 依存はありません。`proto/` へのプロジェクト参照はありません。

## 起動

`Tsuzuri.exe` を起動します（1 つのファイルだけで動き、.NET のインストールは不要です）。版を入れ替えるときは、動いている Tsuzuri を閉じてから新しいほうを起動してください。設定・接続・ゲーム登録は、どの版でも同じ場所を使います。

1. 「Dropbox につなぐ」を押し、ブラウザで接続を許可します。
2. 「ゲームを追加」（`Ctrl+N`）で実行ファイルかショートカットを選びます。`.exe` / `.lnk` をウィンドウへ落としても追加できます。セーブの場所が見つからなければ「別のフォルダを選ぶ」で指定します。
3. 一覧でゲームを選び、「続きから」（初回は「はじめから」）を押します。最新のセーブを取り込んでから起動し、終了後は書き込みが落ち着いてから送ります。一覧で `Enter` またはダブルクリックでも始められます。
4. 2 台目でも Dropbox につなぐと、1 台目で登録したゲームが「この PC では未設定」と並びます。「この PC で設定する」で実行ファイルを選びます。「ゲームを追加」から選んだときは、実行ファイル名・製品名・題名がすべて同じなら自動で結び付けます。`SiglusEngine.exe` のようにエンジン共通の実行ファイルで題名が違うときは、同じゲームかどうかを確認します。この PC で登録済みのゲームも確認の対象です。

## 画面

左がゲームの一覧、右が選んだゲームです。右側の「セーブの記録」は、どちらの PC でいつ、どれだけ遊んで保存したかを 2 本の線で示し、いまこの PC にあるセーブに印を付けます。

| したいこと | 場所 |
| --- | --- |
| セーブを手で送る・取り込む、バックアップを開く | 「セーブ」 |
| ゲームやセーブのフォルダを開く、ゲームの場所を変える、登録情報を見る、登録を外す | 「その他」 |
| 並び替え（最近遊んだ順・題名順・長く遊んだ順） | 一覧の左上 |
| 題名・エンジン名で探す | 一覧の右上、`Ctrl+F` |
| 接続と一覧の更新、接続の解除 | 右上の「Dropbox」。更新は `F5` でも |
| 明るい画面・暗い画面 | 右上の月・太陽。未設定なら Windows に合わせます |

Dropbox の横の点は、緑が接続中、赤がつながらない、灰が未接続です。オフラインでも、この PC のセーブで遊べます。起動前の同期ができないときは「もう一度つなぐ」「このまま始める」「やめる」から選びます。終了後のセーブは未送信として残り、次につながったときに送ります。

両方の PC でセーブが変わっていたときは、新しいほうを自動で採用します。上書きする前のセーブは、いつも先に Dropbox へバックアップします。登録を外しても、セーブ・共有ゲーム・履歴は残ります。

## セーブの場所の検出

次のエンジンを見分けて、保存先を候補に出します。

- 国内のエンジン: 吉里吉里、SiglusEngine / RealLive、TyranoScript、BGI、Artemis、CatSystem2、YU-RIS、QLIE、AdvHD、FVP、System4 / System3.x、CMVS、Nitroplus、Majiro、EntisGLS、Escude、NScripter、LiveMaker、Suika2 / Light.vn、Softpal、AGE、MUSICA、NeXAS、rUGP、Malie、CIRCUS、ExHIBIT、AI5WIN / AI6WIN、Leaf / AQUAPLUS、IKURA GDL、ShiinaRio、RScript、Lucifen、YUKA、TanukiSoft、Tactics、GXP、Marble、LucaSystem
- ゲーム制作ツール・汎用エンジン: RPG ツクール、WOLF RPG エディター、SRPG Studio、Ren'Py、Unity、Unreal、Godot、GameMaker、Cocos2d-x、Adobe AIR、Adventure Game Studio、Electron / NW.js

1.5.0 で増えたエンジンのうち、実際のゲームで確かめたのは Softpal と Majiro（アーカイブの先頭での判別）だけです。エンジンが分からなくても、よくある名前のセーブフォルダ、題名・会社名・実行ファイル名と同じ名前のフォルダ（ドキュメント、保存したゲーム、AppData、ProgramData、パブリックのドキュメント）、実行ファイルの横にあるセーブらしいファイルから候補を探します。

- ゲーム本体と同じフォルダにセーブを置くゲームは、`save*.dat;kidoku.dat` のように `;` で区切ったファイル名のパターンで、セーブだけを対象にします。`.dat`・`.txt`・`.ini` などゲーム本体にも使われる拡張子は、`*.dat` のようには指定できず、先頭に名前が必要です。
- ブラウザと同じ仕組みで保存するゲーム（TyranoScript の初期設定、Electron / NW.js）は、そのゲーム専用の保存フォルダだと分かるときだけ、初めから選びます。ひな形の名前のままで他のゲームと共用になるフォルダは候補に出しません。

### 2 台の版をそろえる

古い版が混ざると、次のゲームは同期できないことがあります。2 台とも同じ版にしてください。

| 登録の内容 | 必要な版 |
| --- | --- |
| `;` を含むパターン | 1.4.0 以降 |
| ゲームフォルダ直下のパターンと、その下のセーブフォルダの組み合わせ | 1.4.3 以降 |
| ProgramData・パブリックのドキュメントにあるセーブ | 1.5.0 以降（古い版では場所を手で指定します） |

## ビルドとテスト

Windows と .NET 10 SDK が必要です。以下は `app/` で実行します。

```powershell
dotnet restore VNsave.sln
dotnet build VNsave.sln -c Release --no-restore
dotnet test VNsave.sln -c Release --no-build --no-restore
dotnet publish src/VNsave.App/VNsave.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o artifacts/win-x64
.\check.ps1 artifacts/win-x64/Tsuzuri.exe artifacts/check
```

画面のテスト（`VNsave.App.Tests`）は、見えない別のデスクトップで本物のウィンドウを動かし、Dropbox とゲームは代役を使います。`check.ps1` は発行した exe を空のデータで一度だけ起動し、画面の画像と結果をフォルダに残して閉じます。

この作業環境では `dotnet` の代わりに `./dotnet.ps1` を使えます。スクリプトは `app/.tools/`、既存の `proto/.tools/`、PATH の順に SDK を探します。後者は開発用 SDK の再利用だけで、アプリのソース参照や実行時依存ではありません。キャッシュと作業ファイルは `app/` 内に置きます。

## データの置き場所

| データ | 保存先 |
| --- | --- |
| 初期の App key・接続設定 | 実行ファイルに埋め込み（元は `src/VNsave.App/appsettings.json`、1.3.1 から） |
| 利用する接続設定 | `%LOCALAPPDATA%\VNsave\settings.json`（初回にコピー） |
| ゲーム登録・端末 ID・前回同期の記録 | 同フォルダの `games.json` |
| 画面の配色（`dark` / `light`） | 同フォルダの `theme.txt` |
| 「セーブの記録」に出す内容 | 同フォルダの `record.json`（消しても、次につながったときに作り直す） |
| ウィンドウの位置と大きさ | 同フォルダの `window.txt`（大きさは 96 DPI 換算） |
| 読み込み済みのゲーム定義と完了マーカー | 同フォルダの `cloud-cache.json`（Dropbox 上の rev と内容ハッシュが同じ間だけ使い、消しても次の起動で取り直す） |
| 固定済みの未送信データ | `pending\<game_id>\<snapshot_id>\` |
| 上書き前のバックアップ | Dropbox の `/vnsave/games/<game_id>/backups/<ID>.zip`（ローカルには残さない。アップロードできなければ上書きしない） |
| プレイ時間 | Dropbox の `/vnsave/games/<game_id>/playtime/`（1 回のプレイごとに 1 ファイル。名前に開始時刻と秒数を含み、一覧だけで 2 台分を合計する） |
| 未送信のプレイ時間 | `playtime\<game_id>\`（送信できたら消す） |
| 動作ログ | `logs\vnsave.log`（トークンは伏せ字） |
| refresh token | Windows 資格情報マネージャーの `VNsave/dropbox` |
| 共有データ | Dropbox App folder の `/vnsave/games/<game_id>/` |

`/app.json`、`/_proto/`、`VNsave.Proto/dropbox`、`%LOCALAPPDATA%\VNsave.Proto\` は使いません。ゲームのプロセスをジョブに入れて終了を待ちます。Tsuzuri を閉じてもゲームは終了させません。管理者権限が必要な場合は、昇格した直接のプロセスの終了を待ちます。

## 判断メモ

- 1.3.0 の改名では、PC 内の `%LOCALAPPDATA%\VNsave`、Dropbox の `/vnsave/...`、資格情報名 `VNsave/dropbox`、`appsettings.json` の名前と内容を維持します。名前空間・プロジェクト名・ソリューション名も従来どおりです。既存の登録・同期記録・ログイン状態を引き継ぐための内部名です。
- 内容ハッシュは、Windows のパス比較に合わせて小文字化した `<論理 ID>/<相対パス>` と SHA-256 の組をパス順に並べ、UTF-8 の JSON 配列にして SHA-256 を取ります。空は「セーブなし」で、新しい空世代は公開しません。
- 双方が変更され保存時刻も同じ場合はクラウドを採用します。世代同士で同時刻なら snapshot_id の辞書順で大きい方です。
- コピー中に変化した場合は全保存先を最大 3 回取り直します。リンク・ジャンクション・ZIP 内の外部パスは拒否します。
- PC 固有の手動保存先はクラウドで `Manual` とし、2 台目で再指定します。入れ子の候補は深い方だけを初期選択します。会社名や、インストール先の 1 つ上のフォルダ名だけで見つけた候補（ブランドのフォルダ）は、別のゲームのセーブを含むことがあるので、候補には出しますが初期選択しません。
- ローカル登録と未送信データはアカウントに結び付け、別アカウントへの誤送信を止めます。クラウド履歴の削除や別アカウントへの移行は実装しません。
- 終了後 30 秒でも書き込みが落ち着かない場合は、アップロードせずエラーにします。ゲーム終了後にアプリを自動終了する機能はありません。
- 一覧の適用・カーソル再取得は [Dropbox 公式スキーマ](https://github.com/dropbox/dropbox-api-spec/blob/main/files.stone)、既知フォルダとジョブ管理は [Microsoft の既知フォルダ一覧](https://learn.microsoft.com/en-us/windows/win32/shell/knownfolderid)・[ジョブへの割り当て](https://learn.microsoft.com/en-us/windows/win32/api/jobapi2/nf-jobapi2-assignprocesstojobobject) に従います。

実アカウント・実ゲームでの同期確認は利用者と Claude が行います。実装時の確認は [VALIDATION.md](VALIDATION.md) に記録します。
