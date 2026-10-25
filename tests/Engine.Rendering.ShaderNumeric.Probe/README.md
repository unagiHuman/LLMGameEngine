# Typed numerical Shader API probe

References one explicitly selected `Engine.Rendering.dll`; it does not build engine projects or run a GPU.

```powershell
.tools/dotnet/dotnet.exe run --project tests/Engine.Rendering.ShaderNumeric.Probe -c Release -p:EngineRenderingAssembly=C:/absolute/runtime/Engine.Rendering.dll
```

Checks CPU meaning, negative `Frac`, scalar/vector construction and selection, exact scalar equality and eager Boolean operands, Fragment/Surface support, Fold/When composition, canonical/source round trips, explicit capability refusal, owner/semantic/stage/index refusal, Source maps, old schema27 canonical bytes, and Native declaration inspection/rejection. It emits explicit JSON without reflection. New generated Slang still needs the parent's limited Cook checks; the probe is not GPU/visual/performance evidence.

The numerical API accepts `None` only. A normal, position or color cannot become numerical data through component extraction. `Clamp` is `min(max(value, lower), upper)`; `Smoothstep` uses the existing guarded division and cubic Hermite polynomial, requires distinct edges, and permits a descending ramp. Bool `And`/`Or`/`Select` keep eager graph operand evaluation; Compute `When` remains the lazy execution API.

Reusable typed functions remain ordinary C# methods or `ShaderComponent<TInput,TOutput>` factories. Save and reuse their returned expression record to share graph nodes; composing again creates nodes again. This change adds no general statement/subgraph compiler or implicit function memoization. InspectCost reports declared structural cost, not GPU timing.

Native limits remain 4096 characters, **64 total opening parentheses**, 16 declared parameters/IR arguments and 32 functions. The historical sea authoring used eight arguments per function; that was narrower than the existing engine contract. Inspection shows both total opening parentheses and maximum observed depth so the two cannot be confused. When Native Source metadata is missing, `InspectNative(program)` supplies a synthetic `<native-inspection>` identity only in its returned DTO. Canonical IR, program provenance and compiler Source maps remain unchanged; this does not restore original C# source.
