# Distribution checklist

Use PowerShell 7 and the SDK pinned by the game as `$sdk`. The game owner must supply real validation and packaging adapters; the SDK cannot infer a universal test for an arbitrary game. Use new output paths and keep the accepted product if a candidate fails.

1. Build the selected supported template for `NativeAOT` with the fixed .NET SDK and Visual Studio C++ tools. Use the resulting product directory as `$product`. For `browser-surface`, perform a normal Release Cook; do not use `-ShaderIteration` for delivery.

   ```powershell
   & "$sdk/build-game.ps1" -Project $game -Runtime NativeAOT -OutputDirectory $product
   ```

2. Provide a game-owned `$fullAdapter` PowerShell script that accepts `-ProductDirectory`, runs every required full validation (including the game's audit and input checks) and exits nonzero on any failure, including failure fields in result JSON. Run the release Shader guard and that adapter:

   ```powershell
   & "$sdk/verify-game.ps1" -ProductDirectory $product -FullValidationScript $fullAdapter
   ```

3. The game must supply `$receipt`, a JSON file whose `receiptKind` is `distribution-validation`, `distributionValidated` is boolean `true`, `status` is `passed`, and `productDirectory` is the matching absolute product path. This is not created by `verify-game.ps1`; daily Build/check receipts are insufficient. Supply a game-owned `$packageAdapter` accepting `-ProductDirectory` and `-OutputZip`; it must create the new ZIP, validate the archive and post-ZIP results, and exit nonzero on failure. The package command runs the full adapter again, both Shader scans and the package adapter:

   ```powershell
   & "$sdk/package-game.ps1" -ProductDirectory $product -Receipt $receipt -OutputZip $newZip -FullValidationScript $fullAdapter -PackageVerificationScript $packageAdapter
   ```

The receipt is not a security signature or a substitute for game-owned checks. See [daily iteration](fast-edit-and-delivery.md) for local caching and Reload; those workflows do not certify delivery.
