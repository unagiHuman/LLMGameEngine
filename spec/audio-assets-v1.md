# Audio Asset・Mixer・Windows連続出力 v1

2026-10-19。[49カテゴリの実装目標](../plans/instant-game-capability-roadmap.md)のP0-04／12、P1-36の基礎。公開型をEngine.Gameplay、取込をEngine.Assets、device adapterをEngine.Platform.Windowsへ置く。[進捗と実結果](../plans/instant-game-audio-progress.md)。

## AssetとCook

`WaveAudioImport.Load/FromBytes`はlittle-endian RIFF/WAVEのmono／stereo、8〜192kHzを扱う。PCM unsigned8／signed16・24・32bit、IEEE float32／64bit、PCM／floatのWAVEFORMATEXTENSIBLEに対応。unknown chunk・奇数padding・data先行を許可し、重複fmt／data、不整合RIFF／block align／byte rate／fact、非有限float、不正channel mask・valid bitsを拒否する。floatの±1を超す値はclampしてInfoに件数を残す。Extensibleの有効bitは左詰め、下位paddingは0とする。[Microsoftの構造体契約](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ksmedia/ns-ksmedia-waveformatextensible)。

`AudioClip`はowned immutable signed Q1.31 PCM。元の24／32bitをPCM16へ先に落とさない。sample総数は16,000,000以下、mono／stereoの全frame。保存形式`AUDIQ001`はmagic8＋rate/channel/sample count各LE32＋PCM LE32＋SHA256。境界・形状・hashを確認してから復元し、`CopyPcmQ31`は防御copyを返す。最大64,000,052byte。file loadは長さを確認してから確保する。

WAV sourceは64MiB以下。全展開式のため、長時間BGMのstreaming、圧縮codec／MP3／Ogg、RF64／RIFX、3ch以上は未対応。PCMだけでなく一時copyとcacheにもメモリを使用する。16,000,000sampleは48kHz stereoで約166秒。長時間再生はloopで可能だが長尺素材のstreamingとは区別する。

`WaveAudioImport.ImportCached`は既存atomic content-addressed `AssetCache`のaudio domain、importer `wave-q31-1`、target `portable-audio-q31-v1`でcanonical clipを共有する。既定source／cook各1MiBを維持する。大きい音声は`AssetCacheLimits`で各64MiB以内を明示する。source変更は別key、既存manifest schemaは変更しない。

## Mixerと時刻

`AudioMixer`は既定48kHz／64voice、最大256voice・32bus。`Play`がowner＋世代のhandleを返し、`Stop/SetPaused/SetGain/Seek`は古い／別mixerのhandleを操作しない。voice／bus／master gainは0〜4000permille。`main`以外は明示`AddBus`。muteはcursorを進め、voice pauseは止める。gainはゲームPCMだけに適用する。

monoは左右へ複製、stereoの順序を保持し、線形補間で出力rateへ変換する。cursorはsource frameとoutput rateを分母とする整数余りで進める。block分割による浮動小数の累積誤差を避ける。loopは`[LoopStartFrame,LoopEndFrame)`、先頭introを含められる。非loopの最後は最後のsampleを補間区間内で保持し、終端後はvoiceを退役する。downsampleのband-limited filter／高品質DSPは未実装。

voiceを64bitで加算後、master gain、signed PCM16への丸め・saturationを行う。`Mix`は1〜8192stereo frameを受ける。再生終了／停止eventは1024件までで古い順に廃棄し、lossを観測できる。完了eventはPCM生成の完了であり、speakerでその瞬間に再生されたという意味ではない。

Audioはpresentation clock。device bufferの先行生成とOS schedulingがあるため、simulationの権威状態／tick／保存に実device cursorやvoice handleを混ぜない。同じclipと同じMix／操作順のoffline PCMは比較できるが、実gameのdevice送信量／SHAはruntime間で同一としない。live mixer／UI一時状態の完全checkpointは未実装。

## Windowsと寿命

`WindowsAudioOutput`は既存waveOut基盤の方式を汎用mixerへ接続する。stereo PCM16、既定1024frame×4buffer、許容64〜8192frame×2〜8buffer。専用workerで継続供給しGPU描画tickへ依存させない。default outputのopen失敗は`AudioOutputException`とnative codeを返し、無音成功へ置き換えない。`Pause/Resume`はdevice API、`StopAndFlush`はmixer停止とqueue reset、`Drain`は再生中voiceとqueueの終了を待つ。

明示`Dispose`でworkerを停止し、reset→返却→unprepare→free→closeする。返却／unprepareに失敗したdriver所有memoryはfreeせず隔離し、fault／不均衡を観測へ残す。resetはqueued bufferを返しdevice clockをresetするため、前のpositionをbaseへ加える。[reset](https://learn.microsoft.com/en-us/windows/win32/api/mmeapi/nf-mmeapi-waveoutreset)／[unprepare](https://learn.microsoft.com/en-us/windows/win32/api/mmeapi/nf-mmeapi-waveoutunprepareheader)／[bufferの準備と返却](https://learn.microsoft.com/en-us/windows/win32/multimedia/audio-data-blocks)。

`Observation`はsubmit／WHDR_DONE／cancel、device frame、peak、送信PCM SHA、handle／native allocation／prepared headerの取得・回収とfaultを示す。[W71](p6-windows-acceptance.md)に従いOS master volumeは変更しない。実driver成功と物理speakerの可聴性を区別する。既定先行量は約85msにOS分が加わり、low latency／underrunなし／WASAPI／hot device changeを認証していない。使用後のDisposeは必須。

## 確認境界

Windows CoreCLR／NativeAOTでCPU各56条件＋実device各6条件、独立DLLゲーム各40Present。GPU／入力と音を接続した例は[AudioSceneStarter](../examples/AudioSceneStarter/README.md)。旧SDKを保持し、新APIと音声templateは[scene-audio SDK](scene-audio-sdk-v1.md)へ同梱した。Web adapter、fade／crossfade／3D位置音、streamingは残務。海の画質・60FPSとは別の機能確認である。
