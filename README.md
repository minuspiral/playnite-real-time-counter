# playnite-real-time-counter

ゲームを「実際にプレイしていた時間」だけ計測する [Playnite](https://playnite.link/) 用プラグインです。

Playnite 標準のプレイ時間は「ゲームが起動していた時間」なので、起動したまま放置した時間も含まれます。このプラグインは無操作の時間(アイドル時間)を除いた実プレイ時間を記録します。

## 機能

- **実プレイ時間の計測**: 一定時間(既定 60 秒)入力がないあいだ、またはゲームが前面にないあいだはカウントを止めます
- **オーバーレイ**: ゲーム中にプレイ時間・アイドル時間・実プレイ時間を画面の隅に表示します。ホットキー(既定 `Shift+Alt+O`)で表示/非表示を切り替えます。既定ではゲーム起動時は非表示です
- **集計ビュー**: ゲーム別・セッション別・日別に、プレイ時間・アイドル時間・実プレイ時間を一覧表示します
- **マイルストーン**: 期限と対象ゲームを決めて進捗を管理できます(GitHub のマイルストーンに近い形式)
- **Playnite のプレイ時間を上書き**(任意): Playnite が記録するプレイ時間を実プレイ時間に置き換えます
- **リモートプレイ対応**: Sunshine / Moonlight などのストリーミング中は、マウスカーソルの動きとクリックでアイドルを判定します
- **GameActivity 連携**(任意): [GameActivity](https://github.com/Lacro59/playnite-gameactivity-plugin) の画面にタブを追加し、セッション時間を実プレイ時間に書き換えます

## インストール

1. [Releases](../../releases) ページから最新の `.pext` ファイルをダウンロード
2. ダウンロードした `.pext` ファイルをダブルクリック、または Playnite にドラッグ&ドロップ
3. Playnite を再起動

## 使い方

インストール後は、Playnite からゲームを起動するだけで計測が始まります。

- **集計ビューを開く**: メインメニュー →「拡張機能」→「Real Time Counter」→「Games activities (実プレイ時間)」
- **ゲームごとの実プレイ時間を見る**: ゲームを右クリック →「Real Time Counter」→「実プレイ時間を表示」
- **マイルストーンにゲームを追加する**: 集計ビューの「マイルストーン」タブで「ゲームを追加」、またはゲームを右クリック →「Real Time Counter」→「マイルストーンに追加」
- **設定**: メインメニュー →「拡張機能」→「Real Time Counter」→「設定を開く」

## スクリーンショット

Playnite の標準テーマで、サンプルデータを表示したものです。

### ゲーム一覧
![ゲーム一覧](docs/screenshots/games.png)

### セッション履歴
![セッション履歴](docs/screenshots/sessions.png)

### 日別集計
![日別集計](docs/screenshots/daily.png)

### マイルストーン
![マイルストーン](docs/screenshots/milestones.png)

### オーバーレイ
![オーバーレイ](docs/screenshots/overlay.png)

### 設定
![設定](docs/screenshots/settings.png)

## アイドル判定について

| モード | 使われる条件 | 判定方法 |
|---|---|---|
| 入力モード | 通常時 | キーボード/マウスの最終入力からの経過時間 + ゲームが前面にあるか |
| カーソルモード | ストリーミング用プロセスの検出時、または設定で常時有効にしたとき | マウスカーソルの移動 + クリック/ホイール |

カーソルモードには次の制限があります。

- キーボードだけの操作はアクティブとして扱われません
- ゲームが前面にあるかどうかは判定しません
- ストリーミング用プロセス(`sunshine` など)が常駐していると、リモート接続していなくてもカーソルモードになります

ゲームパッドの入力は、どちらのモードでも検出されません。

## 注意事項

- オーバーレイは DirectX の排他フルスクリーンでは表示されません(ウィンドウ / ボーダレスフルスクリーンに対応)
- 「Playnite のプレイ時間を上書き」「GameActivity のセッション記録を上書き」は既定で OFF です。ON にすると Playnite / GameActivity 側のデータを書き換えます。元のセッション時間はこのプラグインのデータフォルダに残ります
- GameActivity 連携は GameActivity の内部構造に依存しているため、GameActivity の更新で動かなくなる可能性があります。GameActivity がなくても、このプラグイン単体で動作します

## データの保存場所

`%APPDATA%\Playnite\ExtensionsData\d5b8f3e1-7c2a-4f9b-9e0c-8a3b1d6e5f7c\`

- `config.json`: 設定
- `<ゲームID>.json`: ゲームごとのセッション履歴
- `milestones.json`: マイルストーン

## ビルド方法

### 前提条件

- .NET SDK(.NET Framework 4.6.2 向けにビルドできるもの)
- Windows

### ビルド

```powershell
dotnet build -c Release
```

`bin\Release\` に `RealTimeCounter.dll`・`extension.yaml`・`icon.png` が出力されます。この 3 ファイルを zip にまとめ、拡張子を `.pext` にするとインストール用パッケージになります。

## ライセンス

[MIT License](LICENSE)
