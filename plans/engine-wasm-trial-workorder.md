# 作業指示書：C# の計算を WebAssembly で動かす試作（取り下げ）

2026-12-20 に書き、2026-12-21 に取り下げた。

この指示書は、Mac で .NET の Mono 方式（`wasm-tools`）を使い、guinea-herd の計算を WebAssembly で測る計画だった。

その後、Windows の WebGPU 段階 1・2（`artifacts/webgpu-win/stage1/`、`stage2/`）で、製品と同じ NativeAOT-LLVM の方式により、次のことが確かめられていたと分かった。

- 計算の DLL（`Engine.Simulation.Fast`、`Engine.Physics.SoftStep` など）が browser-wasm で compile でき、win-x64 と hash が一致する。
- Node の wasm は win-x64 とほぼ同じ速さ。

そこで、guinea-herd の計算の測定は、段階 2 の作りを使って Windows で行う。後継は [WebGPU 段階 3 の指示書](webgpu-windows-stage3-workorder.md)。Mac は、できた site をブラウザ（Chrome、Safari）で測る役に回る。
