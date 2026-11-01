# Surface resource付きShader schemaの読込（2026-11-01）

Shader IR writerはsurface resourceを含むschema 14／15／19を生成できたが、readerのresource検査とschema 6との排他検査がこれらを除外し、保存後の読込を `SHADER_SCHEMA_UNSUPPORTED` で拒否した。readerの両条件をwriterと整合させた。schema 26はfragment専用でsurface resourceを持つprogramをwriterのstage検査が拒否する。その他の未対応schema・stage・resource検査、writerと保存形式は維持する。[契約](../spec/render-60fps-priority-v1.md#surface-resourceを含む既存schemaの読込2026-11-01)。

`eng/verify-shader-surface-schema.ps1` でschema 14／15／19・normal／roughness・image／bufferを別processで往復。旧writerのschema 14／15／19固定hash、schema 19の生成source・cache keyと2 rootのCPU参照値、旧schema 1固定hash、schema 6の往復、schema 3への偽装拒否を確認。変更前DLLと修正後DLLは既存水面Cookの旧IR 18件の読込結果・hashが一致。[独立source確認](../artifacts/schema-fix-isolated/reader.log)／[旧DLL](../artifacts/schema-fix-isolated/old-scan.txt)／[修正後](../artifacts/schema-fix-isolated/new-scan.txt)。対象Buildは警告0・エラー0。GPU描画や未対応な組合せの一般受入は対象外。
