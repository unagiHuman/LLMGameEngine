# P6 新ゲーム開発統合 — deterministic Undo ID 補遺 v5

2026-10-01。既存v1〜v4/fixture/freezeは変更しない。採用draftの `undoTxId` requestは元applied transactionのIDを指定し、inverse transaction IDを直接指定しない。v1 fixtureの固定inverse `66000000-0000-4000-8000-000000000002` は転記時の差分として本補遺の算出値へ置き換える。Source追加開始後・当該対照試験前の追加具体化である。

Public factoryは厳密UTF-8 `p6-development-undo-v1\n` + originalTxId + `\n` + currentDataRevisionのinvariant decimal文字列をSHA256する。末尾LFは付けない。先頭32hexを取り、canonical UUID textのversion nibble(index12)を8、variant(index16)を10(binary)へ設定する（当該hex digitの下位2bitを保つ）。8-4-4-4-12のD形式小文字で保存し、request→inverse→pending→journal→restore/replayの同一IDを結ぶ。GUID byte-arrayの混合endiannessによる別IDを採用しない。

元disableTxId `66000000-0000-4000-8000-000000000001`、currentDataRevision=1の期待SHA256は `6d77dee877cb3e1b2ba7c15e27099cca7e27b74aa8fb9f64d08c459bdfb9f479`、inverseIdは `6d77dee8-77cb-8e1b-aba7-c15e27099cca`。currentrevision/元TxIdが異なる場合は同式で別IDとなり、run内duplicate/stale/inconsistent Undoを拒否する。物理/epoch/transaction意味と旧数値・画像予算は変更しない。
