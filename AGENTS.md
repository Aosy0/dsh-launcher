# DSH Launcher — エージェント引き継ぎ

dsh（DeepSeek Harness）のランチャー。Windows 版は WPF/.NET 9 アプリと CLI が同一 exe、
macOS 版は SwiftUI + AppKit のメニューバーアプリと CLI（`mac/`）。作業ディレクトリはこのフォルダ。
応対は日本語で行う。

## 必ず守ること

- **バージョン**: `<Version>` の更新と `dist\dshl.exe` の更新は**リリースを指示されたときだけ**
  行う（画面右下と `dshl --version` はアセンブリ由来）。通常の不具合修正ではバージョンを上げない。
  macOS 版も同じ `<Version>` を `mac/build.sh` が読む（個別のバージョン番号は持たない）。
  Run workflow 経由のリリースでは `<Version>` は Actions が更新し、`dist\dshl.exe` は更新しない。
- **push**: 自分から push しない。通常の修正はコミットまでで止め、push はユーザーが明示的に
  push / リリースを指示したときだけ行う。
- **リリース**: ユーザーが明示的にリリースを指示したときだけ行う。配布物は GitHub Actions
  （`.github/workflows/release.yml`）が `v*` タグ push、または Actions の「Run workflow」
  （`workflow_dispatch`）で作る。Run workflow は csproj の `<Version>` を更新する
  `release/vX.Y.Z-<run_id>` ブランチを作り、PR を作成して自動マージし、マージコミットに
  タグを push して同じ実行で Release まで作る（main は PR 必須の ruleset があるため直接 push
  しない。`dist\dshl.exe` は更新しない）。タグ `vX.Y.Z` は csproj の `<Version>` と一致させる
  （不一致はワークフローが失敗）。PR を自動マージできない場合は PR を残して失敗するので、
  手でマージしてからタグを push する。手順は docs/DEVELOPMENT.md「リリース」。タグ push と
  GitHub Release は DSH の push ガードで確認されるため、指示のない限り実行しない。
  アイコンは `src/DshLauncher/app.ico`（`python tools/make-icon.py` で生成、直接編集しない）。
- **名称とライセンス**: 本プロジェクトは **MIT**。非公式ツールであることを README と Release 本文に明記する。
  プロジェクト名は「DSH」、フルネーム「DeepSeek Harness」は互換性の説明にのみ使う
  （上流 https://github.com/deepseek-ai/deepseek-harness/blob/master/BRAND_GUIDELINES.md に従う）。
- **置き換え前**: 実行中の `dshl` は `dist\dshl.exe` をロックする。プロセスを停止してから publish。
- **dsh の起動方式**: タスクスケジューラ＋`wscript` の非表示ランチャーを維持する。
  アプリや SSH から `dsh web` を直接起動すると、CLI のパイプ待ちや SSH セッション終了で落ちる。
- **ローカル起動コマンド**: `dsh <profile> --port <port> --no-open`。
  `dsh web --profile web` は「プロファイル二重指定」で失敗する。
- **リモート Windows**: `.ps1` は UTF-8 BOM 付きで配置。`$Profile` は PowerShell の自動変数なので使わない
  （`$ProfileName`）。dsh は `%APPDATA%\npm\dsh.cmd` を優先（`.ps1` シムは cmd.exe で実行不可）。
- **UI**: 操作中（起動/再起動/停止/セットアップ）は一覧を再描画せず、経過テキストだけ更新する。
  再描画するとインジケータバーのアニメーションがリセットされる。
- **PWA を開く（ブラウザの Web アプリ）**: **選択中のマシン**（ローカルならこの PC）を対象にし、ボトムバー右とトレイ最上位に置く。CLI はこの PC 用の `dshl pwa --open`。
  リモートは `hosts.json` の `url` → 起動ログの非ループバック URL の順に候補を出し、その origin の app id で
  インストール済みのアプリを開く。無ければ URL をブラウザで開いてインストールを案内し、**リモートのループバック URL は
  開かない**（この PC からは届かない）。
  対象は Chromium 系（Chrome / Edge / Brave / Vivaldi / Chromium、Brave は Beta/Dev/Nightly も）。検出は各ブラウザの
  `<User Data>\<Profile>\Web Applications\_crx_<id>`（Edge は `_crx__<id>`）、起動はブラウザ同梱の proxy
  （`chrome_proxy.exe` / `msedge_proxy.exe`）に `--profile-directory` `--app-id`。app id は manifest id の
  **二重 SHA-256**。`.lnk` 解析・ブラウザ内部 DB の中身は使わない（選定にプロファイルの `History` の
  更新時刻だけ見る）。検出は `dshl pwa --json`（`browser` / `browsers`）。
  複数のブラウザ（同一ブラウザの複数プロファイルも）に同じ PWA があると、最後に使ったブラウザ
  （`History` の更新時刻が最新）を選ぶ。固定するには `hosts.json` のマシンに `"pwa": "Vivaldi"` の
  ようにブラウザ名を書く（そのブラウザに PWA が無くなれば最近使ったものに戻る）。
  **ユーザー向け文言は特定ブラウザ名を出さず「ブラウザ」に統一**する。
- **PWA の初回認証**: 401 を検知したら `PwaAuth.cs` が `$DSH_HOME/.credentials.yaml` の browser-session secret から
  署名クッキー（`dsh-auth-*`）を生成し、非表示のアプリウィンドウ＋一時ローカルページでブラウザに設定して開き直す。
  認証状態は `%APPDATA%\DshLauncher\pwa-auth.json` とウィンドウタイトルで判断する。対象は `127.0.0.1` の PWA のみ。
- **新しいブラウザの認証 URL**: `AuthUrl.cs`（リモートは `Tunnel.cs`）。起動ログ（ローカルは
  `%APPDATA%\DshLauncher\logs\<id>.log`、リモートは `~/.dsh/dshl/dsh.log` と `~/.dsh/logs/*.log`
  （マシン自身の起動スクリプトが `dsh web` を回している場合）/ Windows は `dsh-<port>.log`、
  `>>` 追記で実行中も読める）の `dsh web: …?token=…` を新しい順に拾い、稼働中のサーバーが
  **3xx（`Set-Cookie: dsh-auth-…` 付き）を返すものだけ**を発行する（再起動前の古い行は 401 で捨てる）。
  検証クライアントは Cookie を保持しない（保持すると古いトークンでも 303 になる）。トークンは保存しない。
  リモートは SSH 転送（`ssh -N -L 127.0.0.1:<local>:127.0.0.1:<port>`）越しに同じ検証をする。
  表示する URL は、`hosts.json` の `url`、無ければ起動ログの非ループバック URL（Tailscale など）を優先し、
  同じネットワーク上のほかの端末から開ける。どちらも無ければ `127.0.0.1:<local>` の**この PC 用**で、
  ランチャー（または `--tunnel` の CLI）の実行中だけ有効。
  UI はボトムバー「認証 URL」（選択中のマシン）・行メニュー・トレイ、CLI は
  `dshl auth-url [--tunnel] [--copy] [--open] [--json]`。macOS 版も同じ
  （`AuthURL.swift` / `SshTunnel.swift`。リモートは SSH 転送、GUI は発行後も転送を保持）。
- **アプリ内更新**: `Update.cs`。`releases/latest` を確認し、実行中の exe と同じ種類のアセットを
  SHA256 検証してから、非表示 PowerShell ヘルパーで exe を差し替えて再起動する（インストーラは呼ばない）。
  UI はステータスバーの「v<ver> に更新」とトレイ通知、CLI は
  `dshl update [--check] [--yes] [--dry-run] [--json]`。
  更新先に書き込めない/別インスタンスが起動中なら実行しない。
  macOS は `mac/Sources/DshLauncherMac/Update.swift`。同じ `releases/latest` / `SHA256SUMS.txt` を
  検証し、`.app` を `ditto` で差し替える一時シェルヘルパーを `nohup` で起動して再起動する。
  Release ワークフロー（`.github/workflows/release.yml`）が Windows と macOS の両方をビルドする。
- **DSH 本体の更新**: `DshUpdate.cs`。現行版はローカルなら `dsh` シム隣の
  `node_modules\@deepseek-ai\dsh\package.json`（読めない時だけ `dsh --version`）、リモートは SSH 越しに
  `dsh --version` で取る（`VersionAsync(machine)`）。npm レジストリの **dist-tags**
  （`latest` / `next` / `alpha` …）から最も新しい版を選び（プレリリースも対象）、比べる。
  チャネル名は UI に併記する（`0.2.2-rc.3（next）`）。
  展開したマシン詳細に全マシンの現行版を出し、新しければ「現行 → 最新（チャネル）」と表示する。
  新しければ詳細に「DSH を更新」ボタン（ローカル・リモート共通）、全マシンに「更新を確認」ボタン。トレイに更新項目、
  CLI は `dshl dsh-update [--check] [--yes] [--dry-run] [--json]`（ローカルのみ）。
  **一覧の行バッジとステータスバーには出さない**（下部バーはランチャー自身の更新だけ。別のマシンを選んでいるのに DSH 更新が並ぶと紛らわしい）。
  更新は**停止 → `npm install -g @deepseek-ai/dsh@<確認した版>`（版を固定）→ 検証 → 起動**
  （稼働していなかったら起動しない。失敗時は元の版で起動し直す）。ローカルの確認は起動直後と6時間ごと
  （リモートは詳細を開いたときと手動ボタン）。**更新インストールはローカルとリモートの両方に対応**
  （リモートは SSH 経由で同じヘルパーの status / stop / start と、そのマシンの `dsh` と同じ npm prefix への `npm install -g` を実行）。
  macOS は `DshUpdate.swift`（ローカルのみ、npm は `DshResolver` が nvm / `~/.npm-global` から解決）。
  Debug ビルドだけ `DSHL_DSH_TAGS` / `DSHL_DSH_NPM` の試験用シームを持つ（`DSHL_DSH_LATEST` は単一タグ用）。

- **プラグインの更新**: `Plugins.cs`（macOS は `Plugins.swift`）。`~/.dsh/profiles/<profile>/package.json` の依存と
  `node_modules/<name>/package.json` の版を node 1 本のプローブで読み（SSH は stdin 渡し）、
  更新先は実行中の DSH と互換な最新版を選ぶ。dist-tags の `latest` が要件を満たせばそれを、満たせなければ
  レジストリの全版（corgi packument）から `latest` 以下で semver 最大の互換版を使う。要件は `engines.dsh`、
  無ければ `@deepseek-ai/dsh` / `@deepseek-ai/dsh-*` の peerDependencies（`DshUpdates.Satisfies` で判定、
  `workspace:` は互換扱い）。合う版が無ければ「対応する版がありません」、最新が非互換なら行のツールチップに
  その要件を出す。反映は `dsh plugin --profile <p> add <name>@<選んだ版>` 経由（DSH の互換ゲートを通すため
  `pnpm update --latest` は使わない）、`link:` / `.tgz` / `github:` はピン留めとして最新確認しない。UI は行の詳細から開く別ページ
  （一覧の下部に「プラグイン N 件 · 更新 M 件」と「開く」）、CLI は `dshl plugins [machine] [--update [--yes]] [--json]`。
  適用後は DSH の再起動で反映する。Windows はリモートも SSH 越しに同じプローブを行う。
  更新前にはインストール済み版の要件も判定し、DSH と非互換で更新先があるプラグインがあれば
  先に更新する（DSH は pnpm が触った非互換プラグインがあると更新操作全体を拒否するため）。
  macOS はローカルのみ（リモートのプラグイン更新は未対応）。
- **低い整合性ラベルに注意**: リポジトリが低い整合性（`icacls .` の `Mandatory Label\Low`）の場所にあると、
  dshl から起動した子プロセスも低い整合性になり、`%APPDATA%` / `%TEMP%` に書けず
  pnpm が `pnpm-store-operation-locks\all-stores.lock` の EACCES（`os error 5`）で失敗する。
  その場所でだけ `icacls <repo> /setintegritylevel "(OI)(CI)medium" /T` で戻す（他のアプリのポリシーは変えない）。

## macOS 版（mac/）

- 実装は **SwiftUI + AppKit のメニューバーアプリ + CLI（同一バイナリ）**。Windows 版とコードは共有しない。
  設計は [DESIGN.md](DESIGN.md) の「13. macOS 版」、使い方は [README.md](README.md)（プラットフォーム別の節）。
- **ビルド・実機検証は Mac**（`ssh macbook`、Apple M1 / macOS 27.0.1 / Xcode 27.2）で行う。
  Windows の `mac/` と `src/DshLauncher/DshLauncher.csproj`（バージョンの情報源）を scp して
  `~/dsh-launcher/mac` で `./build.sh`。`mac/.build/` と `mac/dist/` は
  git 管理外（zip は配布時に Release 添付）。
- ローカル起動は **ユーザー LaunchAgent**
  （`~/Library/LaunchAgents/io.github.aosy0.dshlauncher.start-<id>.plist`）で、
  `RunAtLoad` 無効 + `launchctl bootstrap` → `kickstart -k`。停止は `bootout` → ポート占有 PID の
  子孫を終了 → plist 削除。Windows の Task Scheduler + wscript に相当する。
  **`dsh web` を直接バックグラウンド起動しない**（SSH セッション終了で落ちる）。
- 起動ログは `~/Library/Application Support/DshLauncher/logs/<id>.log`。認証 URL はこのログの
  `dsh web:` 行だけを根拠にし、**3xx + `Set-Cookie: dsh-auth-…`** で検証する。検証クライアントは
  Cookie を保持せずリダイレクトも追わない（古いトークンの誤判定を防ぐ）。トークンは保存しない。
- PWA は `~/Applications` の `Chrome Apps.localized` などの `.app` の Info.plist
  （`CrAppModeShortcutID` / `CrAppModeShortcutURL`）で検出して `open -a`。ブラウザ内部 DB は読まない。
  PWA の初回認証は `PwaAuth.swift` が browser-session secret から署名クッキーを作り、
  一時ローカルページをブラウザで開いて設定する（認証ページのタブは残る）。
- Mac 版のバージョンは **Windows 版と同じ**。`mac/build.sh` が
  `src/DshLauncher/DshLauncher.csproj` の `<Version>` を読み、Info.plist と `dshl --version` に反映する。
  個別のバージョン番号は持たない。**リリース指示があるまで上げない**。
- Mac 実機の GUI 検証は、SSH からの `screencapture` が TCC で失敗するため、`logs/app.log`・
  プロセスの存在・HTTP 401/303・`lsappinfo` で行う。画面確認は人手。
- Mac 上の dsh は `~/.npm-global/bin/dsh`（nvm の Node 24.16.0 を直接呼ぶラッパー）。
  ローカル 3080 はランチャー（launchd）管理。検証用ラボは `--config /tmp/dshl-lab.json` と
  `~/.dsh-lab`（port 3090 / profile labweb）を使い、本番 3080 を触らない。

## 詳細ドキュメント

| 内容 | 場所 |
|---|---|
| 使い方・現状・実測 | [README.md](README.md) |
| macOS 版の使い方・ビルド | [README.md](README.md)（macOS の節） |
| 設計・決定事項・デザイン | [DESIGN.md](DESIGN.md) |
| 開発手順・構成・トラブルシュート | [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) |
