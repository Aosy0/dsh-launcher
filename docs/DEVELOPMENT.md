# 開発メモ（DSH Launcher）

`AGENTS.md` の詳細版。実装・変更・障害対応のときに読む。

## 構成

```
dsh-launcher/
├─ AGENTS.md                 # セッション引き継ぎ（最小）
├─ README.md                 # 使い方・現状・インストール手順
├─ DESIGN.md                 # 設計・デザイン・決定事項
├─ docs/DEVELOPMENT.md       # このファイル
├─ .github/workflows/release.yml  # v* タグ → ビルドして GitHub Release を作成
├─ install.ps1               # 配布用インストーラ（latest を取得・検証・配置）
├─ tools/make-icon.py        # app.ico の生成（Pillow が必要）
├─ src/DshLauncher/
│  ├─ DshLauncher.csproj     # net9.0-windows / UseWPF / UseWindowsForms / <Version> / ApplicationIcon
│  ├─ app.ico                # アプリアイコン（make-icon.py で生成。直接編集しない）
│  ├─ Program.cs             # WinExe。引数あり→CLI、無し/gui→WPF。ConsoleBridge
│  ├─ AppInfo                # バージョン文字列（アセンブリ由来）
│  ├─ Model.cs               # hosts.json、MachineStatus、ポート検出（netstat）
│  ├─ Local.cs               # ローカル起動/停止/状態（タスクスケジューラ起動）
│  ├─ Remote.cs              # SSH、リモート検出/操作、agent.sh / agent.ps1
│  ├─ BrowserApp.cs          # ブラウザの Web アプリ（PWA）検出・起動（app id 算出、プロファイル走査）
│  ├─ PwaAuth.cs             # PWA の初回認証（署名クッキー発行・ブラウザ設定・認証状態）
│  ├─ AuthUrl.cs             # 新しいブラウザの認証 URL（起動ログの ?token= をクッキー発行で検証して発行）
│  ├─ Tunnel.cs              # リモート認証 URL 用の SSH 転送（ssh -N -L、GUI 終了時に破棄）
│  ├─ Update.cs               # アプリ内更新（Releases 確認・SHA256 検証・exe 差し替え・再起動）
│  ├─ DshUpdate.cs           # DSH 本体の更新（npm latest の確認・停止/インストール/起動・版比較）
│  ├─ Setup.cs               # RemoteSetup/SetupScripts（Node+dsh 導入）、Ps1Encoding(BOM)
│  ├─ Cli.cs                 # dshl サブコマンド、MachineOps
│  ├─ Ui.cs                  # 一覧ウィンドウ・トレイ・テーマ・LoadingBar
│  └─ Dialogs.cs             # 確認/名前変更/マシン追加/ログ（すべてコピー可能）
├─ design/                   # v1/v2/v3 のモックと実機キャプチャ
└─ dist/dshl.exe             # publish 成果物（リポジトリ内での実行用）
```

## ビルドと配布

```powershell
cd src/DshLauncher
dotnet build -c Debug
dotnet publish -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o C:\Users\koboy\Documents\dsh-launcher\dist
```

- publish 前に `Get-Process dshl | Stop-Process -Force`（実行中だと `MSB4018` で失敗）
- `dist\dshl.exe` は framework-dependent 単一 exe（約 0.5MB。アイコン込み）。.NET 9 Desktop Runtime が必要
- 起動: `dist\dshl.exe`。CLI: 同じ exe に `dshl status|start|stop|restart|setup|rename|machines|logs|url|open|pwa|--version`
- アイコンは `python tools/make-icon.py` で `src/DshLauncher/app.ico` を再生成する（Pillow が必要。ico はコミットする）

## リリース（GitHub Releases）

配布物は GitHub Actions が作る。**タグと csproj の `<Version>` は一致させる**（ワークフローが検証して失敗する）。
macOS 版も同じ `<Version>` を `mac/build.sh` が読む（個別のバージョン番号は持たない）。
`release.yml` は Windows と macOS の両方をビルドし、1 つの Release に添付する。macOS は
`macos-15` ランナーで `mac/build.sh` を実行し、`DSHLauncher-<ver>-mac-<arch>.zip` を作る。
手元で確認する場合も同じ `mac/build.sh` を使う。

### Actions の Run workflow からリリースする（エージェント不要）

1. GitHub の Actions → `release` → **Run workflow** を開く
2. Branch: `main` を選ぶ（それ以外はワークフローが拒否する）
3. version: 空なら csproj の patch を1つ上げる。`0.1.24` のように指定もできる（`v` は不要）
4. dry_run: チェックするとバージョン計算だけ行い、ブランチ・PR・タグ・Release を作らない
5. **Run workflow** を押す

実行内容:

- `main` を checkout し、`release/vX.Y.Z-<run_id>` ブランチで `<Version>` を更新して
  `chore(release): vX.Y.Z をリリースする` をコミットする
- `main` への PR を作成し、`gh pr merge --merge` で自動マージする（main は PR 必須の
  ruleset があるため、Actions から main へ直接 push しない）
- マージコミットに `vX.Y.Z` タグを作成して push する。同じ実行内でビルドするため、タグ push で
  別のワークフローは起動しない
- PR を自動マージできない場合（承認やチェックが追加された場合など）は PR を残して失敗する。
  その場合は PR を手でマージし、`git fetch origin main && git tag vX.Y.Z origin/main &&
  git push origin vX.Y.Z` でタグを push すると、従来のタグ push 経路でリリースできる
- 自己完結 exe、framework-dependent exe、`install.ps1`、`SHA256SUMS.txt` を作り、
  Release を作成して `.github/release-header.md` を本文の先頭に置く
- macOS の `DSHLauncher-<ver>-mac-<arch>.zip` も同じ Release に添付する（`macos-15`）
- `dist\dshl.exe` はこの経路では更新しない。配布物は Release のアセット。必要なときだけ
  手元で publish する（下記）
- Run workflow は `github-actions[bot]` 名義で PR を作る。PR のコミットは bot に attribution
  されるため、`Protect main` の「unattributed changes の追加承認」は要求されない（確認済み）。
  将来 ruleset を変えて承認必須にした場合は、上記のとおり PR を残して失敗する
- この経路は GitHub Actions の `GITHUB_TOKEN` で PR を作成・マージする。リポジトリ設定
  「Allow GitHub Actions to create and approve pull requests」を有効にしておく
  （`gh api -X PUT repos/Aosy0/dsh-launcher/actions/permissions/workflow
  -F can_approve_pull_request_reviews=true`）。無効な場合は PR 作成で失敗する

### 手元からタグを push してリリースする（従来の手順）

1. `src/DshLauncher/DshLauncher.csproj` の `<Version>` を上げる（例 `0.1.24`）
2. ビルドして `dist\dshl.exe` を更新する。Mac の zip はリリースワークフローが `mac/build.sh` で作る
   （手元で確認する場合のみ Mac でも実行する）。README / このファイルを更新
3. リリースブランチを作って PR にし、main へマージする（main は PR 必須）:
   `git switch -c release/v0.1.24`
   `git add -- src/DshLauncher/DshLauncher.csproj dist/dshl.exe README.md docs/DEVELOPMENT.md`
   `git commit -m "chore(release): v0.1.24 をリリースする"`
   `git push -u origin release/v0.1.24`
   `gh pr create --base main --head release/v0.1.24 --fill`
   `gh pr merge --merge`
4. main のマージコミットにタグを付けて push:
   `git fetch origin main; git tag v0.1.24 origin/main; git push origin v0.1.24`
5. Actions が自動で実行される:
   - 自己完結の単一 exe `dshl-<ver>-win-x64.exe`（約 70MB、.NET 不要）
   - framework-dependent `dshl-<ver>-win-x64-framework-dependent.exe`（約 0.5MB）
   - macOS `DSHLauncher-<ver>-mac-<arch>.zip`（`macos-15`、ad-hoc 署名）
   - `install.ps1` と `SHA256SUMS.txt`
   を添付した Release を作成（`gh release create --generate-notes`）
   インストール先には `install.ps1` / `update.cmd` / `uninstall.cmd` が置かれ、実行ポリシーに関係なく更新・削除できる
6. Release 本文の先頭には `.github/release-header.md`（非公式の断り書き＋インストール1行）が自動で前置される
   （workflow の「Prepend unofficial-tool header」）
7. 確認: `gh run list --workflow release.yml` / `gh release view v0.1.24` /
   インストール動作は `.\install.ps1 -Version v0.1.24 -InstallDir $env:TEMP\dshl-test -NoShortcut` で確認できる

- リポジトリの Actions は public リポジトリで自動実行される。手動実行は Actions の
  **Run workflow** から。タグ push だけでも動く
- 署名はしていないため、初回実行時に SmartScreen の警告が出る（README に案内あり）

## 実行時データ（秘密情報なし）

| 種類 | 場所 |
|---|---|
| 設定 | `%APPDATA%\DshLauncher\hosts.json`（camelCase。`machines[]`） |
| PWA 認証の記憶 | `%APPDATA%\DshLauncher\pwa-auth.json`（ブラウザ・プロファイル・authority・有効期限。秘密情報なし） |
| PWA 認証の secret | `$DSH_HOME/.credentials.yaml` の `client-connection/browser-session`（DSH が管理。ランチャーは読むだけで変更しない） |
| 更新用の一時ファイル | `%TEMP%\dshl-update-*`（ダウンロードした exe と置き換え用ヘルパー .ps1。適用後にヘルパーが移動・削除） |
| ローカル起動ログ | `%APPDATA%\DshLauncher\logs\<id>.log` |
| DSH 更新ログ | `%APPDATA%\DshLauncher\logs\dsh-update.log`（`npm install -g` の出力と終了コード） |
| リモートセットアップログ | `%APPDATA%\DshLauncher\logs\<id>-setup.log` |
| ローカル起動スクリプト | `%APPDATA%\DshLauncher\run\<id>.cmd` / `<id>.vbs` |
| リモートヘルパー(Linux) | `~/.dsh/dshl/agent.sh`（+ `setup.sh`） |
| リモートヘルパー(Windows) | `%USERPROFILE%\.dsh\dshl\agent.ps1`（+ `setup.ps1`） |
| Windows リモートの起動物 | `%USERPROFILE%\.dsh\dshl\run-<port>.cmd/.vbs`、`dsh-<port>.log` |
| タスクスケジューラ | `DshLauncher\start-<id>`（ローカル）/ `DshLauncher\remote-<port>`（Windows リモート） |

## 設計上の重要な決定（壊すと再発する）

1. **起動は Task Scheduler 経由 + wscript 非表示**
   - アプリから子プロセスとして起動すると、CLI をパイプで使ったとき親が待ち続ける／SSH セッション終了で子が死ぬ。
   - ローカル: `run-<id>.cmd`（User スコープの OPENCODE_* キーを registry から読む）を `run-<id>.vbs` が隠して起動。
   - Windows リモート: agent.ps1 が `run-<port>.cmd/.vbs` を書き、`schtasks /Create /IT` → `/Run`。
   - 停止時はポート占有プロセスのツリー kill → タスク削除 → 残った cmd ラッパー削除。
2. **プロファイルは位置引数**: `dsh <profile> --port <port> --no-open`。
3. **ポート検出は netstat**（管理者不要）。`Get-NetTCPConnection` はリモートの PowerShell で使用。
4. **SSH 検出は PATH を自分で構築**: nvm / `~/.dsh/runtime/node` / `~/.dsh/npm-global` を前置してから
   `node -v` / `command -v dsh` を実行（非対話 SSH は nvm を読まない）。
5. **Windows .ps1 は UTF-8 BOM**: 5.1 が BOM なしを CP932 として読むため、日本語入りだと構文破壊。
6. **`$Profile` 禁止**: PowerShell の自動変数。`$ProfileName` を使う。
7. **`Get-Command dsh` より `%APPDATA%\npm\dsh.cmd`**: 環境によって `.ps1` シムが返り cmd.exe で動かない。
8. **UI は再描画を抑制**: 操作中に `RebuildList()` を呼ぶと LoadingBar の Storyboard がリセットされ、
   「左から出たバーが途中で消える」ように見える。`UpdateBusyLabels()` のみ呼ぶ。
9. **ダイアログ**: ウィンドウ全体の `DragMove()` はマウスをキャプチャしてボタンを飲む。
   非インタラクティブ領域だけドラッグ。ボタンは必ず実 `Button`（ControlTemplate 付き）。
10. **バージョン**: `<Version>` を上げる。UI 右下と `dshl --version` はアセンブリから取得。
11. **PWA を開くは選択中のマシン**（`BrowserApp.cs`）:
    - 導線はボトムバー右の主ボタンとトレイ最上位。行メニュー・マシン別サブメニューには出さない
      （1 つのボタンで、選択中のマシンの PWA を開く）。
    - ローカルは `127.0.0.1`、リモートは `hosts.json` の `url` → 起動ログの非ループバック URL の順に
      app id を探す。無ければ URL をブラウザで開いて案内し、リモートのループバックは開かない。
    - 対象は Chromium 系（Chrome / Edge / Brave / Vivaldi / Chromium。Brave は Beta/Dev/Nightly も）。
      同じ PWA が複数にあればプロファイルの `History` 更新時刻が最新のブラウザを選び、`hosts.json` の
      `pwa`（ブラウザ名）で固定できる。
      ユーザー向け文言は特定ブラウザ名を出さず「ブラウザ」に統一する。
    - app id = `GenerateId(SHA256(manifest id))` = **二重 SHA-256**（先頭16バイトを a–p へ）。
      DSH の manifest は `start_url: "./"` なので manifest id は URL のディレクトリ（既定 `http://host:port/`）。
    - 判定は各ブラウザの `<User Data>\<Profile>\Web Applications\_crx_<id>`（Edge は `_crx__<id>`）/
      `Manifest Resources\<id>` の実フォルダのみ。`.lnk` 解析・ブラウザ内部 DB の中身は使わない
      （選定は `History` の更新時刻だけ。壊れやすい解析はしない）。
    - 起動はブラウザ同梱の proxy（`chrome_proxy.exe` / `msedge_proxy.exe`）に
      `--profile-directory="Profile N" --app-id=<id>`。無ければブラウザ exe。
    - ローカル DSH は `127.0.0.1` / `localhost` の両表記を試す。
    - 検出結果は `dshl pwa --json`（`browser` / `browsers`） / `dshl pwa --dry-run` で確認できる。
12. **PWA の初回認証はクッキー再生成で自動化**（`PwaAuth.cs`）:
    - DSH の Web UI は `dsh-auth-<authority の SHA-256>` という署名つき HttpOnly クッキーで保護される
      （`@deepseek-ai/dsh-client-connection` の browser-session）。通常は dsh web の起動時ログ（`?token=` 付き URL）
      を開いて取得するが、PWA の自動認証は「401 を待ってから URL を開き直す」ことを避けるため、このログには依存しない
      （ログは `>>` 追記なので実行中も読める。URL が要る用途は 14 の `AuthUrl.cs`）。
    - 代わりに `$DSH_HOME/.credentials.yaml` の `client-connection/browser-session` secret から
      **同じ形式のクッキーを生成**し、サーバーへ Cookie ヘッダで 200 を確認してから、
      `127.0.0.1` の一時 HTTP サーバー（`Set-Cookie` + DSH へ 302）を**非表示のアプリウィンドウ**で開いて設定する。
      クッキーはポート非依存なので `127.0.0.1:<ephemeral>` から `127.0.0.1:3080` に有効。
    - ペイロードは `{"version":1,"authority","issuedAt","expiresAt"}`、`v1.<b64url(body)>.<b64url(HMAC-SHA256(secret, body))>`。
      `expiresAt - issuedAt` はプロファイルの `cookieMaxAgeDays`（既定 30、最大 400 日相当に丸め）以下にする。
    - 認証済み判定は、PWA ウィンドウタイトル（401 は authority、認証済みはアプリ名）と
      `%APPDATA%\DshLauncher\pwa-auth.json` の両方。401 のときだけ認証を更新して開き直す。
    - 自動認証は `http://127.0.0.1:<port>` の PWA のみ（https のオリジンにはクッキーを設定できない）。
    　手動検証は `dshl pwa --json`（`authenticated` / `authAvailable`）、`dshl pwa --open`。

13. **アプリ内更新は exe を直接差し替える**（Update.cs）:
    - 確認は GitHub Releases の eleases/latest（起動6秒後と6時間ごと + 手動）。
    - 実行中の exe と同じ種類のアセット（自己完結 / framework-dependent）を選び、SHA256SUMS.txt と照合する。
      自己完結かどうかは exe サイズ > 20MB で判定。
    - 適用は**非表示の PowerShell ヘルパー**（UTF-8 BOM）が「プロセス終了待ち（最大60秒）→ Move-Item →
      Start-Process」を行う。アプリはヘルパー起動後に終了する。インストーラは呼ばない（ポータブル配置でも更新できる）。
    - 事前条件: 更新先に書き込めること、同じ exe の別インスタンスが無いこと。満たさなければ理由を返す。
    - 更新確認の失敗はサイレント（手動確認時のみダイアログ）。UI はステータスバーのリンクとトレイのバルーン/メニュー。
14. **新しいブラウザの認証 URL は起動ログ + クッキー発行の確認**（`AuthUrl.cs`）:
    - dsh web の launch token はプロセスごとの乱数で、永続化されない。起動時に
      `dsh web: <url>?token=...` として 1 回だけ stdout に出る（`printUrl` 既定 true）。
    - ランチャーの起動スクリプトは `>>` 追記なので、実行中も `FileShare.ReadWrite` でログを読める。
      末尾 256 KB から `dsh web: <url>` を新しい順に最大 6 件拾う。
    - 再起動前のトークンもログに残るため、**必ず実行中サーバーへ `http://127.0.0.1:<port>/?token=…` を投げて
      3xx + `Set-Cookie: dsh-auth-…` を確認**する（古いトークンは 401）。これを省くと再起動後に古い URL を配ってしまう。
    - 検証クライアントは **Cookie を保持しない**（`UseCookies = false`）。サーバーは有効な Cookie 付きの
      リクエストも 303 で通すため、保持すると再起動前の古いトークンを有効と誤認する。
    - トークンは authority に依存しない。主 URL は `hosts.json` の `url` → ログの非ループバック URL →
      `http://127.0.0.1:<port>/` の順で決め、ループバック版も併記する。
    - トークンはファイルへ保存しない。UI/CLI の出力が唯一の配布経路（ダイアログにも注意書き）。
    - **リモート**: 起動ログは SSH で読む（POSIX `tail -n 2000 ~/.dsh/dshl/dsh.log` /
      Windows `Get-Content ~/.dsh/dshl/dsh-<port>.log -Tail 2000`）。検証は `Tunnel.cs` の
      `ssh -N -o BatchMode=yes -o ExitOnForwardFailure=yes
      -L 127.0.0.1:<13080+>:127.0.0.1:<port> <alias>` 越しに `http://127.0.0.1:<local>/?token=…` へ行う。
      リモート dsh は loopback 接続・loopback Host として扱うため、`publicUrl` / `trustedHosts` の設定は不要。
      Cookie の authority は `127.0.0.1:<local>` になる。転送は machine.Id ごとに使い回し、
      GUI の `OnExit` で `SshTunnels.DisposeAll()`。CLI は `--tunnel` で Ctrl+C まで維持し、
      ssh が死んだら「SSH トンネルが切れました。」で exit 1。ポートは 13080 から空きを探す。
      リモートの URL はこの PC のブラウザ専用（他端末からは開けない）。
15. **DSH 本体の更新（ローカル・リモートとも対応）・版を固定**（`DshUpdate.cs`）:
    - 最新版は npm レジストリの **dist-tags**（`https://registry.npmjs.org/-/package/@deepseek-ai/dsh/dist-tags`）
      から取る。すべてのタグ（`latest` / `next` / `alpha` …）を semver で比べ、最も新しい版を候補にする
      （プレリリースも対象。同値なら `latest` を優先）。`latest` 固定にしないのは、`next` にだけ
      RC が載ることがあるため。
    - インストール済みの版は `dsh.cmd` の隣の `node_modules/@deepseek-ai/dsh/package.json` を読む
      （node の起動 ≈1 秒を避けるため）。読めないときだけ `dsh --version` にフォールバックする。
    - 比較はプレリリース順序込みの semver（`0.2.2-rc.1 < 0.2.2-rc.3 < 0.2.2`）。npm の `latest` が
      RC のこともあるため文字列比較は使わない。候補のチャネル名は UI・確認ダイアログ・CLI に出し、
      **自動では入れない**（将来のメジャーのプレリリースも semver 上は候補になる）。
    - **ランチャーは止めずに DSH だけ再起動する**。停止完了（ポートが閉じる）を待ってから
      `npm install -g @deepseek-ai/dsh@<ver>`（最大 10 分）。完了後に `package.json` を読み直して版を
      検証し、稼働中だったときだけ起動し直す。失敗時は元の版で起動し直し、理由と npm 出力末尾 6 行を返す。
    - npm は `%ProgramFiles%\nodejs\npm.cmd` → `%APPDATA%\npm\npm.cmd` → `where npm` の順で解決し、
      **cmd.exe の `/c` で引用符を二重にする**（`/d /c ""C:\Program Files\nodejs\npm.cmd" install -g …"`）。
      `ProcessStartInfo.ArgumentList` で `/c` に渡すと引用符が壊れる。
    - リモートも GUI から更新できる。SSH 経由で同じヘルパーの status / stop → `npm install -g`
      （POSIX は `dsh` と同じ npm prefix が書き込めれば `--prefix` に指定、Windows は PowerShell で
      `npm.cmd` を優先）→ `dsh --version` で検証 → 稼働中だったときだけ start。CLI はローカルのみ。
      macOS は `DshUpdate.swift` で同じ流れ（npm は `DshResolver` が解決）。
    - Debug ビルドだけ `DSHL_DSH_LATEST`（最新版の差し替え）と `DSHL_DSH_NPM`（npm の差し替え）を読む。
      **リリースビルドには入らない**。実機確認はこの 2 つで行う。
## テスト手順（本番 3080 を触らない）

1. テスト設定を作る（別 DSH_HOME・別ポート）:
   `%TEMP%\dshl-test-hosts.json`
   ```json
   {"version":1,"machines":[{"id":"lab","kind":"local","name":"lab","profile":"labweb","port":3090,
     "environment":{"DSH_HOME":"C:\\Users\\koboy\\.dsh-oc-lab"}}]}
   ```
2. `dshl.exe gui --config <そのパス>` で起動
3. CLI: `dshl start lab --config <path> --json` → `status` → `stop`
4. UI 自動操作（UIAutomation）でボタンを押す検証が可能:
   - `AutomationElement` を ProcessId で取得し、`ControlType.Button` + `Name` で検索 → `InvokePattern`
   - ダイアログはオーナー付きのため root 直下に出ない。`EnumWindows` + `GetWindowText` でハンドルを探す
5. ウィンドウ画像は `PrintWindow(hwnd, hdc, 2)` で取得（画面キャプチャより確実）
6. PWA の検出・起動・認証:
   - `dshl pwa` が `DeepSeek Harness  <appId>  Profile N  <url>` と実行行を出す
   - `dshl pwa --json` で `browser`（起動に使うブラウザ）・`browsers`（検出したブラウザ一覧）・
     `authenticated`（認証状態）・`authAvailable`（自動認証の可否）を確認できる
   - `dshl pwa --dry-run` が `<browser proxy> --profile-directory=... --app-id=...` を返す
   - GUI のボトムバー「PWA を開く」を `InvokePattern` で押すと既存のアプリウィンドウへフォーカス
     （重複ウィンドウは作られない）。未インストールなら案内ダイアログ
   - 初回認証（401）の検証は、クッキーを消した別ブラウザプロファイルで行うのが安全。手順:
     `~/.dsh/.credentials.yaml` の secret からクッキーを計算 → `127.0.0.1` の一時 HTTP ページで
     `Set-Cookie` → `brave.exe --user-data-dir=<temp> --app=http://127.0.0.1:<ephemeral>/` を開き、
     タイトルがアプリ名になれば成功（Cookie DB にも `dsh-auth-*` が残る）

7. アプリ内更新の検証（リリースを汚さない）:
   - dotnet publish ... -p:Version=0.1.0 -o %TEMP%\dshl-update-test で**古いバージョン番号のコピー**を作る
   - dshl.exe update --check --json で available: true と選ばれる asset を確認
   - dshl.exe update でダウンロード → SHA256 検証 → 差し替え → 再起動（--version が最新になる）を確認
   - GUI はコピーを起動し、6秒後にステータスバー/トレイに通知が出ることを確認。リンクを押すと確認ダイアログ → 更新 → 再起動
   - 検証後は %TEMP%\dshl-update-test のプロセスを止めて削除する
8. 新しいブラウザの認証 URL:
   - `dshl auth-url --json` が `ok` / `url` / `localUrl` / `externalUrl` / `token` / `pid` / `message` を返す（稼働中のローカル DSH）
   - `dshl auth-url` の stdout は URL 1 行（パイプで受ける）。`--copy` / `--open` は副作用あり
   - 失敗系の見分け: 停止中 →「DSH が停止しています」、ログに起動行なし →「取得できません」、
     古いトークンだけ（別プロセスのログを使う等）→「古くなっています」
   - 古いトークンの検証は、`logs\<別id>.log` に過去の `dsh web:` 行がある状態で、その id のローカル設定を
     稼働中ポートに向けると 401 判定を再現できる
   - GUI はボトムバー「認証 URL」を `InvokePattern` で押し、ダイアログの URL・コピー・「ブラウザで開く」を確認
     （ダイアログは `PrintWindow(hwnd, hdc, 2)` で撮る）
    - リモート: `dshl auth-url <machine> --tunnel` が URL を出し、`--json` なら `ok` と URL。
      `curl.exe --max-redirs 0 "<url>"` が `303` + `Set-Cookie: dsh-auth-…`、トークン無しの
      `http://127.0.0.1:<local>/` が `401` になることを確認する。転送の ssh を止めると
      「SSH トンネルが切れました。」で exit 1 になり、ポートが閉じる
    - macOS: 同じ確認を `dshl auth-url <machine> --tunnel --json` と `curl --max-redirs 0` で行う。
      GUI の「認証 URL」は選択中のマシンに追従し、リモートなら発行後も `ssh -N -L` を保持する。
   - DSH のツール実行から GUI/exe を起動すると **Low 整合性**になり、ssh-agent の名前付きパイプを
     開けず `Permission denied (publickey,password)` になることがある（ssh 単体は通る）。
     その場合は `dotnet src\DshLauncher\bin\Debug\net9.0-windows\dshl.dll <args>`（Medium）で CLI を検証する。
     通常の起動（エクスプローラー / スタートメニュー）は Medium
9. 認証 URL の実効性: 返った URL を Cookie の無いブラウザプロファイルで開き、DSH の画面（401 でない）に
   なることを確認する。同じ URL を再び開いても 303 で通る（トークンは使い捨てではない）。
10. DSH 本体の更新（本番の dsh を変えない）:
    - `dshl dsh-update --check --json --config <ラボ>` が `current` / `target` / `channel` / `available` /
      `tags` を返す。更新不要なら終了コード 2、必要なら 0（`--check`）。実レジストリでは
      `latest=0.2.2-rc.1` / `next=0.2.2-rc.3` のとき target が `0.2.2-rc.3`・channel が `next` になる。
    - Debug ビルドに `DSHL_DSH_TAGS='latest=0.2.2-rc.1,next=0.2.2-rc.3'` を付けると `available: true` と
      実行コマンドが出る（`DSHL_DSH_LATEST` は単一 `latest` タグ用に残している）。選択の確認は
      次の組み合わせで行う: `rc.3`（next が新しい）/ `rc.10`（数値比較）/ `0.2.3-rc.1`（次のマイナーの
      プレリリース）/ `0.2.1-rc.1`（latest が新しい）/ 同値（latest を優先）/ `alpha` のみ（更新なし）。
      `--dry-run` は停止・インストール・起動の予定だけを表示する。
    - インストール経路は `DSHL_DSH_NPM=<ダミー.cmd>` に差し替える。ダミーは受け取った引数を stdout に出し、
      任意の終了コードを返す（例: `echo ARGS: %*` → `exit /b 3`）。成功・npm 失敗・版検証ミスの 3 系統を
      本物の npm install なしで確認できる。成功経路では `dsh --version` が変わらないので
      「別の場所の dsh が優先されている可能性」の警告になる（仕様どおり）。
    - GUI は `dotnet dshl.dll gui --config <ラボ>`（または Debug exe）+ `DSHL_DSH_TAGS` で起動し、
      詳細の `0.2.2-rc.1 → 0.2.2-rc.3（next）` と「DSH を更新」ボタンを UIAutomation
      （`Name` 検索 / `InvokePattern`）で確認する。行バッジとステータスバーには出ないことも確認する。
      確認ダイアログは `EnumWindows` + `GetWindowText` でハンドルを取り、
      `PrintWindow(hwnd, hdc, 2)` でキャプチャする。**本番 3080 は停止しない**（ラボのポートを使う）。
## トラブルシュート

| 症状 | 対処 |
|---|---|
| CLI 出力が file リダイレクトで空 | WinExe+AttachConsole の制約。パイプ（`\| Out-String`）で受ける |
| publish が `MSB4018` | 実行中の dshl が exe をロック。停止してから publish |
| 起動が「timeout waiting for port」 | ログ確認（`logs\<id>.log` / リモートの `dsh*.log`）。プロファイル名・dsh パス・BOM を疑う |
| リモートで「dsh が見つかりません」 | PATH 構築（nvm/ポータブル）と `.cmd` 優先を確認。`agent.sh/ps1` を再配置 |
| セットアップ失敗 | `logs\<id>-setup.log` を確認。Node 24.9+ / npm 到達性 / BOM |
| タスクが Running のまま残る | 旧ビルド（cmd 直接起動）の残り。停止/再起動で掃除される |
| 「PWA が見つかりません」 | `dshl pwa --json` で `browser` / `browsers` / appId / profile を確認。各ブラウザのプロファイル（例 Chrome: `%LOCALAPPDATA%\Google\Chrome\User Data\Profile N\Web Applications\_crx_<id>`、Edge は `_crx__<id>`）に実フォルダがあるか。ローカル DSH の URL（host/port）がインストール時と一致しているか |
| 「認証を更新しましたが、PWA が認証状態になりません」 | `dshl pwa --json` の `authAvailable` と `%APPDATA%\DshLauncher\pwa-auth.json` を確認。`$DSH_HOME/.credentials.yaml` に `client-connection/browser-session` があるか、PWA を `http://127.0.0.1:<port>` からインストールしたか（https オリジンは自動認証の対象外）。DSH 再起動後に再試行 |
| 「認証 URL」を発行できない | `dshl auth-url --json` の `message` を確認。停止中なら起動する。ログ（`logs\<id>.log`）に `dsh web: …?token=…` があるか（`printUrl: false` だと出ない）、ランチャー経由で起動したか。再起動前の古い URL は 401 になる（`AuthUrl.cs` は 3xx + `Set-Cookie: dsh-auth-…` で検証して選ぶ） |
| リモートの「認証 URL」を発行できない | GUI は自動で転送を作る。CLI は `--tunnel` が必須。`dshl status <machine>` が到達不可なら鍵 / ssh-agent、`dshl auth-url <machine> --tunnel --json` の `message`、リモートの `~/.dsh/dshl/dsh.log`（Windows は `dsh-<port>.log`）に `dsh web: …?token=…` があるかを見る。URL はこの PC のブラウザ専用で、ランチャーの実行中だけ有効 |
| ランチャー経由の SSH だけ `Permission denied (publickey,password)` | ssh 単体は通るのにランチャーだけ失敗する場合、プロセスの整合性（Low=4096）で ssh-agent の名前付きパイプを開けていない。DSH のツール実行から起動した場合は `dotnet ...\dshl.dll`（Medium）で切り分ける。通常起動は Medium |

| 更新が「別の DSH Launcher が起動中」で止まる | 他のランチャー（トレイ常駐）を終了してから再実行。同一 exe がロックされている |
| 更新後に起動しない | %TEMP%\dshl-update-* の状態を確認。exe が差し替わっていれば手動起動で復帰可能。ウイルス対策が exe をロックしていないか確認 |
| ビルドし直した exe で SmartScreen の確認が出る | 未署名でハッシュが変わるため（旧 exe の評価は引き継がれない）。「詳細情報」→「実行」で進む。恒久対策はコード署名（未対応）。Defender の検出ではないことは `Get-MpThreatDetection` と `MpCmdRun -Scan -ScanType 3 -File <exe>` で確認できる |
| 詳細に「DSH を更新」が出ない | ローカルは `dshl dsh-update --check --json` の `current` / `target`、リモートは「更新を確認」の結果を確認。npm レジストリに到達できるか、ローカルは `%APPDATA%\npm\node_modules\@deepseek-ai\dsh\package.json` があるか（無ければ `dsh --version` にフォールバック）、リモートは `dsh --version` が取れるか |
| DSH の更新が「npm install に失敗」 | `%APPDATA%\DshLauncher\logs\dsh-update.log` の末尾を確認。ローカルは `npm` が PATH か `%ProgramFiles%\nodejs\npm.cmd` にあるか、リモートは SSH 越しに `dsh` と `npm` が見つかるか。DSH は元の版で起動し直している |
| DSH の更新が「別の場所の dsh が優先」 | インストール先（npm prefix）と起動している `dsh.cmd` がずれている。`where dsh` と `npm config get prefix` を比べる |
| 更新が「停止に失敗したため更新しませんでした（port still in use）」 | ランチャーが DSH のワークスペース（例: `dsh-launcher\dist`）の中から起動され、Windows サンドボックスで **Low 整合性**になっている。Low からは Medium の DSH を `taskkill` できず（"not found"）、`schtasks` の作成・実行・終了も拒否される。`%LOCALAPPDATA%\Programs\DshLauncher\dshl.exe`（ワークスペース外）から起動する。判別はフォルダの `icacls` に `Mandatory Label\Low` があるか、起動したプロセスの整合性（Medium=8192 / Low=4096） |
## 既知の未対応

- URL（Tailscale）の設定 UI（今は `hosts.json` の `url` を直接編集）
- リモート認証 URL の GUI 実機確認（CLI・HTTP は実機確認済み）
- 9台以上での絞り込み欄の表示テスト（実装済みだが未検証）
- GUI からのリモートセットアップ実行の実機確認（CLI では検証済み）
- アプリ終了時にトレイを残すか終了するかの設定
- macOS 版のプラグイン更新のリモート対応（今はローカルのみ）
- リモートマシンの DSH 本体更新の GUI 実機確認（実装済み、CLI はローカルのみ）

## macOS 版（mac/）

Windows 版と同じ機能を SwiftUI + AppKit で実装したもの。設計は [DESIGN.md](../DESIGN.md)
「13. macOS 版」、使い方は [README.md](../README.md) の macOS の節。

### ビルドと配置

```sh
# Mac 実機（ssh macbook、Apple M1 / macOS 27.0.1 / Xcode 27.2）
cd mac
./build.sh              # dist/DSH Launcher.app / dist/dshl / dist/DSHLauncher-<version>-mac-<arch>.zip
./install.sh            # ~/Applications と ~/.local/bin/dshl に配置
./check.sh              # ビルド + .app / CLI / csproj のバージョン一致確認
./uninstall.sh [--purge]
```

- Windows からは `scp -r mac macbook:~/dsh-launcher/` で同期し、バージョンのために
  `src/DshLauncher/DshLauncher.csproj` も置いてから
  `cd ~/dsh-launcher/mac && ./build.sh` を実行する:
  ```sh
  ssh macbook 'mkdir -p ~/dsh-launcher/src/DshLauncher'
  scp src/DshLauncher/DshLauncher.csproj macbook:~/dsh-launcher/src/DshLauncher/
  ```
  `mac/.build/` と `mac/dist/` は git 管理外。
- Swift のビルドは Mac 実機で行う（Windows に Swift ツールチェーンはない）。
- アイコンは `mac/Support/AppIcon-1024.png`（Windows 版 `app.ico` と同じ意図）から
  `sips` + `iconutil` で生成。`app.ico` を変えたら `python tools/make-mac-icon.py` で
  PNG も作り直す（Pillow が必要。PNG はコミットする）。
- 署名は ad-hoc のみ（`codesign --force --sign -`）。公証はしない。
- バージョンは Windows 版と同じ。`mac/build.sh` が `src/DshLauncher/DshLauncher.csproj` の
  `<Version>` を読んで Info.plist（`CFBundleShortVersionString` / `CFBundleVersion`）に書き込み、
  `dshl --version` はバンドルの値を表示する。`VERSION=... ./build.sh` で上書きもできるが、
  通常は csproj だけを更新する。

### 構成

| ファイル | 役割 |
|---|---|
| `Entry` 相当（`main.swift`） | GUI / CLI 分岐。GUI は**同期トップレベル**から `MainActor.assumeIsolated` で開始 |
| `App.swift` | NSStatusItem（メニューバー）・NSWindow・メインメニュー |
| `AppState.swift` | 5秒ポーリング、操作、シート状態、集計 |
| `Model.swift` | Machine / hosts.json / 状態 / Paths |
| `CLI.swift` | `dshl` サブコマンド + 開発用 `snapshot` |
| `LocalMachine.swift` | LaunchAgent の生成・bootstrap/kickstart・停止・ログ |
| `RemoteMachine.swift` | SSH プローブ、ヘルパー配置、操作、ログ |
| `AgentScripts.swift` | `agent.sh` / `agent.ps1`（raw string） |
| `RemoteSetup.swift` | Node 24.9+ / dsh のセットアップ |
| `DshResolver.swift` | nvm / npm-global / Homebrew / ポータブル Node の解決 |
| `AuthURL.swift` | `dsh web:` ログの token 検証と URL 発行 |
| `BrowserApp.swift` | `~/Applications/*.localized` の Web アプリ検出・起動 |
| `UI/` | Theme / Components / MainView / Dialogs |

### 落とし穴（再発しやすい）

1. **`NSApplication.run()` を MainActor タスク内で呼ばない**
   - `@main` の async main から `MainActor.run { AppMain.run() }` すると、MainActor タスクが
     戻らず、`AppState.startPolling()` の `Task` が永久に実行されない（UI は出るが状態が
     更新されない）。`main.swift` の同期トップレベルから `MainActor.assumeIsolated` で開始する。
2. **`NSApplication.delegate` は弱参照**
   - `AppMain.retainedDelegate` で強参照する。保持しないと起動後に AppDelegate が解放される。
3. **launchd は GUI アプリの PATH を継承しない**
   - 起動スクリプトで `PATH` を明示し、nvm / `~/.npm-global/bin` / `/opt/homebrew/bin` /
     `~/.dsh/runtime/node` から Node 24.9+ と dsh を解決する。`RunAtLoad` は無効。
4. **macOS の `netstat -ltn` は `127.0.0.1.3080`（ドット区切り）**
   - ポート判定は `[:.]$PORT` でマッチし、`ss` が無い環境では `lsof` も使う。
5. **`setsid` / `ss` / `stat -c` / `timeout` は macOS に無い**
   - リモート `agent.sh` は nohup + pgrep/lsof で停止。検証コマンドで `timeout` を使わない。
6. **SSH からの `screencapture` は TCC で失敗**
   - UI 検証は `logs/app.log`・`lsappinfo`・HTTP 401/303・`dshl snapshot` で行う。
7. **token は起動ログに平文で残る**
   - `~/Library/Application Support/DshLauncher/logs/<id>.log` は 0600、フォルダは 0700。
     共有時は `?token=` を伏せる。
8. **PWA 検出は Windows と別方式**
   - Windows の `Web Applications\_crx_<id>` は macOS には無い。`~/Applications/<ブランド>
     Apps.localized/*.app/Contents/Info.plist` の `CrAppModeShortcutID` / `URL` を読む。
     app id は manifest id の二重 SHA-256 → a–p（`http://127.0.0.1:3080/` は
     `hgiemfgfjhalibdoboikeiepnnjapnpc`）。

### テスト手順（本番 3080 を触らない）

```sh
# ラボ: 別 DSH_HOME・別ポート
mkdir -p ~/.dsh-lab/profiles && cp -R ~/.dsh/profiles/web ~/.dsh-lab/profiles/labweb
cat > /tmp/dshl-lab.json <<'EOF'
{"version":1,"machines":[{"id":"lab","kind":"Local","name":"lab","sshAlias":null,
 "platform":"auto","profile":"labweb","port":3090,"url":null,"pinned":true,
 "environment":{"DSH_HOME":"/Users/<you>/.dsh-lab"}}]}
EOF
dshl start lab --config /tmp/dshl-lab.json --json
dshl status lab --config /tmp/dshl-lab.json --json   # 稼働中 / PID
curl -s -o /dev/null -w '%{http_code}\n' http://127.0.0.1:3090/   # 401
dshl auth-url --config /tmp/dshl-lab.json --json      # ok + token
dshl restart lab --config /tmp/dshl-lab.json --json   # PID が変わる
dshl stop lab --config /tmp/dshl-lab.json --json      # ポートが閉じ、plist が消える
```

- リモート: `ssh minipc`（Linux）と `ssh cps`（Windows）が Mac から通る。
  `dshl status` / `logs` / `setup` / `start` / `stop` を確認済み。minipc の HTTP は
  SSH 越しに `curl http://127.0.0.1:3080/` で 401。
- PWA 検出: `~/Applications/Chrome Apps.localized/<name>.app/Contents/Info.plist` に
  `CrAppModeShortcutID` / `CrAppModeShortcutURL` を持つ偽アプリを作り、
  `dshl pwa --json` が検出することを確認（確認後は削除）。
- アプリ内更新: ローカルの Release を一時的に作り、`dshl update --check --json` の
  `available` / `asset`、`dshl update --dry-run`、`dshl update --yes` の
  差し替え→再起動→`--version` を確認する。検証後は元の `.app` に戻す。
  検証は GitHub のテスト用 Release（prerelease）で行い、本番の latest を汚さない。
- DSH 本体の更新: `dshl dsh-update --check --json`、`--dry-run`、`--yes` を
  ラボの dsh で確認。npm は `DshResolver` が nvm / `~/.npm-global` から解決する。
- プラグイン: `dshl plugins --json` の一覧、`dshl plugins --update --yes` の 1 件更新。
  適用後は DSH を再起動して反映を確認する。
- PWA 初回認証: `dshl pwa --open` で認証ページがブラウザに開き、PWA が 401 でなくなること。
  認証ページのタブが残る（macOS の仕様）。
- UI: `dshl snapshot /tmp/ui.png` でオフスクリーン描画。`design/mac-v1.png` はこの出力。
  実画面の確認は人手（SSH からは TCC で不可）。

### 配布

- `.github/workflows/release.yml` が `v*` タグ push または手動実行で Windows と macOS の両方を
  ビルドし、1 つの GitHub Release に添付する。macOS は `macos-15` ランナーで `mac/build.sh` を
  実行し、`DSHLauncher-<version>-mac-<arch>.zip` を `mac/dist` からアップロードする。
- 自動更新は `releases/latest` の `SHA256SUMS.txt` と zip を使う。タグと csproj の
  `<Version>` が一致しないとリリースジョブが失敗する。
- 署名・公証は未対応（ad-hoc 署名）。配布時は README の Gatekeeper 手順を添える。
