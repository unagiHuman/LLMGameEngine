# Mac / Apple Silicon · js-three

Verify the ZIP SHA-256 against a trusted copy before extracting. Run `/bin/sh ./install.sh` here.
For local files add `--downloads /path/to/downloads`. Use the printed PATH command for this terminal.
Run `engine doctor`, then `engine new js-three Lake`, `cd Lake` and `engine dev`.
Keep addons-<id>-macos-arm64.zip here or in the parent folder. In the game run `engine modules list`
and `engine add ocean` (or specify `--source <folder-or-zip>`). See Lake/README.md. Run `engine uninstall --yes` to remove the selected SDK and retain your game and tools.
For a local .app, keep macos-arm64-<id>.zip next to the addons ZIP. Install Xcode Command Line Tools
(xcode-select --install), then run `engine release` in Lake. Local ad hoc signature only. No Developer ID or notarization.
For an app on your own iPhone, keep ios-arm64-<id>.zip there too, install Xcode and see "iPhone app" in Lake/README.md.
