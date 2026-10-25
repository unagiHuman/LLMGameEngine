# Find the pinned SDK from any directory

Generated games contain `sdk-path.txt`, matching their manifest's relative SDK path. Resolve it against the locator's directory:

```powershell
$locator = Get-Item -LiteralPath 'C:/absolute/path/to/MyGame/sdk-path.txt'
$sdk = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(), $locator.DirectoryName)
& "$sdk/find-api.ps1" -Type Engine.Gameplay.Scene.UiDocument
& "$sdk/find-api.ps1" -Type UiDocument -Member AddImage
```

For older games, read `game-sdk-manifest.json` by absolute path and resolve `.binarySdk.sdkRoot` against that manifest's directory. The locator is discovery only; build/run still validate the pinned SDK manifest/hash. `find-api.ps1 -Regex -Type 'Scene|Camera' -Limit 3 -MaxMembers 5` explicitly opts into regex; default queries use literal substrings. Empty searches return `API_FIND_EMPTY` with nearby real full names, also in `-Json`. Truncation reports counts and a narrower query hint without dumping omitted types.
