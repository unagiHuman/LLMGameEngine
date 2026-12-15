# Distribution checklist

1. Use the development session to check visuals while editing. Skip product builds.
2. When the visuals are ready, close the development window and run `-Deliver` once.
3. Review GPU mean, p95 and FPS in `summary.txt`. If performance is too slow, return to development.

~~~powershell
$sdk = (Get-Content ./sdk-path.txt -Raw).Trim()
& "$sdk/release-game.ps1" -Project . -Deliver deliverables
~~~

The default builds or reuses NativeAOT, checks the complete product inventory and launches the staged product once for a 30-second measurement on view 1. This also checks startup. A failed launch, crash, missing Present or incomplete measurement leaves the previous delivery in place. A completed run replaces it regardless of speed. Read `stats.txt` for the raw results and `delivery.json` for timings, hashes and warnings.

Use a new destination outside the SDK and source, or the reserved `deliverables` child of the game. Relative paths start in your working directory. The SDK refuses unrelated destinations and preserves modified trees at the printed backup path. Keep notes outside the generated tree. The game owns caches in `.cache` and receipts in `.runs`.

Add only what you need.

| Option | Result |
| --- | --- |
| `-Views '1..9'` | Development PNGs in `images/`. Matching fixed captures are reused. Missing shots use a running or temporary session. See [times and reuse](fast-edit-and-delivery.md#deliver). |
| `-ProductCaptures` with `-Views` | Individual NativeAOT captures. A matching launch shot counts once. |
| `-Stats 1` (default) | Measure the product on view 1. Pass another view ID to switch views. |
| `-Stats 0` | Skip the measurement and check startup with a single product capture. |
| `-LaunchCheck` | Add a product capture on view 1 at the first `-CaptureSeconds` value (default 0). `-CheckView side` enables it on another view. A matching development image must be byte-identical. |
| `-Zip` | Local ZIP with file hashes checked. |
| `-FullCheck` | Standard full validation, including the declaration and optional hook. Add `-Zip` to run the distribution package checks as well. |

An unchanged source and assets, matching SDK and host, product bytes and build receipt allow build and Cook reuse. `-NoReuse` forces a rebuild. For a formal release, use the following workflow.

## Standalone release and additional checks

Before delivery, smoke the normal launch without arguments using `check-game.ps1 -Gpu -Smoke -AsLaunched -Launcher <name>.cmd`; captures that hide UI cannot detect UI limits or defects.

`release-game.ps1` performs a standard distribution check with a new output directory. It builds a Windows NativeAOT candidate, checks the product, writes a `distribution-validation` receipt, creates a ZIP, reads and extracts it, checks all extracted files, and recaptures the declared archive views. Failure returns a nonzero exit code and `result.json`; previous products and archives are not overwritten. The release Shader guard still scans the product before and after validation and scans the ZIP.

```powershell
& "$sdk/release-game.ps1" -Project $game -OutputDirectory $newRelease
```

Use the development session for intermediate checks, then perform NativeAOT, full validation and ZIP once at delivery. After a change, call `release-game` again: it rebuilds and repackages, and reuses a passed full validation only when the complete product, adapter, inputs, SDK and GPU key and saved reference images match. `-NoReuse` forces all checks to run. `DISTRIBUTION_FULL_CHECK_REUSED` identifies a reused receipt; `DISTRIBUTION_FULL_CHECK_NOT_REUSED` explains a fallback. Custom adapter folders over 64 MiB are not reusable.

When the fixed SDK is not discoverable, pass `-Dotnet <path-to-dotnet.exe>`; it is validated as .NET SDK 10.0.403 before Build and used by verification and packaging as well. `DISTRIBUTION_DOTNET_INVALID` means that explicit host is missing, unusable or the wrong version. The ordinary host search order is unchanged when omitted.

A `game-skeleton` project needs no declaration: the default uses its offscreen capture and three seconds of window frame statistics. Its fixed shaders are included in the candidate. Other compatible hosts supply `distribution-validation.json` in the game or use `-Declaration <path>`. The host must be a Windows NativeAOT executable, support its declared command arguments, and use the current SDK's Forward renderer/presenter owners so that the opt-in resource receipt is available. Unsupported hosts are rejected; a process exit by itself is not a proof of owner recovery. `-ProductDirectory` can inspect an existing NativeAOT candidate; it does not build it.

For window statistics the presenter records the first completed Present. The verifier reports launch through that point as `startupSeconds` and the remaining process time as `wallSeconds`. Startup over 60 seconds raises `DISTRIBUTION_STARTUP_TIMEOUT`. Rebuild older products if the first Present marker is missing. The skeleton starts collecting frame intervals after that first display. A custom host must likewise exclude setup from its reported duration and frame times. Both measured duration and wall time must reach the requested seconds, with at least two intervals and finite, positive mean and p95. Check the required and actual values in `DISTRIBUTION_STATS_FAILED`.

Example for a host with three views and a named statistics line:

```json
{
  "schemaVersion": 1,
  "views": [
    { "id": "front", "args": ["--view", "1", "--capture", "1", "--out", "{capture}"], "extension": "png", "package": true },
    { "id": "side", "args": ["--view", "2", "--capture", "1", "--out", "{capture}"], "extension": "png", "package": true },
    { "id": "wide", "args": ["--view", "3", "--capture", "1", "--out", "{capture}"], "extension": "png", "package": false }
  ],
  "stats": {
    "seconds": 3,
    "args": ["--stats", "--stats-seconds", "{seconds}"],
    "pattern": "stats: (?<frames>[0-9]+) frames over (?<seconds>[0-9.]+) s[\\s\\S]*?mean frame (?<mean>[0-9.]+) ms[\\s\\S]*?p95 frame (?<p95>[0-9.]+) ms"
  },
  "allowedWarnings": []
}
```

Each view needs one `{capture}` argument; use `png` or `ppm` and select one or two archive views. Other placeholders are `{seconds}`, `{shaders}` and `{runOutput}`. The statistics regex must name `frames`, `seconds`, `mean`, and `p95` and is bounded by a timeout. `allowedWarnings` contains complete-line regular expressions for known stderr warnings; it cannot permit a fatal, Vulkan/device-lost, or Shader error. Optional `input` is `{ "script": "input.json", "frames": 30 }`, relative to the declaration, and uses the SDK window-script protocol during the stats run. A host must support that protocol. `sdkFiles`, if supplied, is an array of up to 16 SDK payload file or directory paths to include in a new product; each copied file must match the bound SDK manifest. Existing products must already contain matching files. Include required third-party notices. A game-specific `-Hook <script.ps1>` runs after standard checks and receives `-ProductDirectory` and `-OutputJson`; it must exit zero and write JSON with `status: "passed"`.

The receipt records the full product file inventory and its content hash, the actual checks and optional hook result. Product identity is rechecked before and after validation and packaging; a different product hash never reuses a validation. The standard check covers only the declared captures, short mean/p95, error logs, engine Forward renderer/presenter owner recovery in the launched process, and ZIP checks. It does **not** certify gameplay correctness, image quality, game-owned, subprocess or third-party resources, or long-run 60 FPS. Add the game's own audit and input assertions through the hook.

## Evaluation and distribution launch options

Declare the camera names on `ISkeletonProductOptions` for a Windows game-skeleton product. Use `--view 1 --capture 5 --out <new.png>` to capture a preset at a fixed tick and `--view 1 --stats` for warmed-up 30-second frame statistics. Pass `--width` and `--height` to choose the client and output pixels. The same names apply during development. See the [launch contract](fast-edit-and-delivery.md#evaluation-and-distribution-launch-options).

In a distribution declaration, use `["--stats", "{seconds}"]` with the standard host. This pattern reads the measured duration, mean and p95:

~~~json
"pattern": "GAME_STATS frames=(?<frames>[0-9]+) requestedSeconds=[0-9.]+ seconds=(?<seconds>[0-9.]+) [^\\r\\n]*meanMs=(?<mean>[0-9.]+) p95Ms=(?<p95>[0-9.]+)"
~~~

## Existing custom adapter path

Existing games can continue supplying the two adapters and their own `distribution-validation` receipt. Daily Build/check receipts are insufficient. The full adapter accepts `-ProductDirectory`; the package adapter accepts `-ProductDirectory` and `-OutputZip`.

```powershell
& "$sdk/verify-game.ps1" -ProductDirectory $product -FullValidationScript $fullAdapter -ReceiptOut $fullReceipt
& "$sdk/package-game.ps1" -ProductDirectory $product -Receipt $receipt -OutputZip $newZip -FullValidationScript $fullAdapter -PackageVerificationScript $packageAdapter -FullValidationReceipt $fullReceipt
```

The receipt must retain `receiptKind: "distribution-validation"`, boolean `distributionValidated: true`, `status: "passed"`, and the matching absolute `productDirectory`. If a receipt supplies `productSha256`, the SDK checks it against all product files at each package boundary. The receipt is not a security signature or a substitute for game-specific checks. See [daily iteration](fast-edit-and-delivery.md) for local caching and Reload; those workflows do not certify delivery.

Find a correction with `find-api.ps1 -Code DISTRIBUTION_DECLARATION` or `find-api.ps1 -Code DISTRIBUTION_RESOURCE_CHECK`; the result JSON and per-run evidence identify the failing stage.
