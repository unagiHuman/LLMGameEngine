# GPU profile出力の保持writer

2026-10-05。opt-inの`ENGINE_GPU_PROFILE_DIRECTORY`によるNDJSON計測だけを対象とする。通常の画像転送・GPU同期・Query・Pass・全メモリ配置receiptを変更しない。実測結果は進捗資料へ別途記録する。

- Renderer／PresenterがUTF8 stagingとJsonWriterを所有し、同じprocess・pathの複数ownerは一つのappend handleを共有する。成功したJSON全体とLFを一回のappendへ渡す。各recordを即時Flushし、順序・全件・UTF8 BOMなしを維持する。非同期queueや遅延receiptは導入しない。
- serialization失敗はファイル変更前に返す。I/O失敗は呼出し元へ返し、成功扱いやrecordの間引きをしない。FlushはOSからの即時読取を保証するためで、従来と同様にfsync／停電時の永続性を追加保証しない。
- 生存中のwriterを読む場合は`FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)`を使う。Windowsの既定`File.ReadAllBytes`／`ReadLines`は既存write handleを許可しないため、通常の読込は最後のownerのDispose後に行う。directory切替・output無効化・最後のownerのDisposeでhandleを閉じる。
- 計測内側のGPU／Renderer時間からJSON出力を除く既存契約を維持する。RPC／producer外側時間には同期出力費用が含まれる。writerの部品測定をGPU速度や長期60FPSの達成として扱わない。
- producerは固定の`transientBufferReuse`を一度観測して全receiptへ保存する。`memory`はlogical resourceごとの行で、alias時の`allocationBytes`を行合計すると同じ物理bufferを重複計上する。実確保はproducer全体の`allocationBytes`とreuse観測のphysical slot／削減量から確認する。

`gpu-profile-output-probe --output <new>`は全receipt bytes、live共有読取、失敗保持とretry、複数owner、handle解放、同receipt256回の旧／新allocationと時間を確認する。GPUは作成しない。

`GpuSharingProbe.Read`のheadless producer側はpipe completionで待機解除する。consumerのHWND pumpは維持する。production Consoleは既存の`Stream.ReadAsync`と高解像度timer／completion messageを維持し、このprobeの1ms pollingをproduction遅延と混同しない。
