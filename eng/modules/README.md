# SDK の所属を決める

1. 標準の js-three を作り、窓を開き、編集を反映するのに必須なら `core`。three.js r174 は一式で扱う。
2. 出力先で決まる部品は `platforms/<id>`。例は Windows 製品用の windows-native。
3. ゲームが選ぶ機能は `addons/<id>`。例は ocean。コアに読み込ませず、アドオンからコアを使う。
4. 制作時だけの道具、資料、作例は `authoring/<id>`。

既存の配置を保つ。Engine.Js、Engine.Js.Game、Engine.Js.Ecs の js/ から来るファイルは
[js.json](js.json) に js/engine/ 以下の相対名を一つずつ書く。他は [owners.json](owners.json)
に SDK からの相対パスを書く。大文字小文字を区別し、`*` は / をまたがず、末尾の `/**` は配下全部。
共有部品のパスは `components/<id>/...` とし、ハッシュは付けない。重複指定は同じ所属でもエラー。

リポジトリ直下で `node eng/modules/check.cjs`（ビルド機に Node.js 22 以降、npm install 不要）。
固定 TypeScript で import、再 export、文字列リテラルの import() と require() を調べる。
実行時に組み立てる名前や DLL 内の登録は対象外。出力一式は `node eng/modules/check.cjs <SDKのパス>`。
SDK ビルドでも開始時と出力確定時に検査する。所属は配布単位の設計で、今は windows-native だけ別送できる。
