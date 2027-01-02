# Error codes

What the codes of three.js games (`js-three`, `js-ecs`) and of the `engine` command mean, and what to do. Look one up without
opening this file:

```powershell
engine explain JS_FORM_INVALID        # or paste the whole message in quotes
& "$sdk/explain-error.ps1" JS_FORM_INVALID
```

A page has a link for each code: `errors.md#js_form_invalid`. Codes of the C# API are answered by the same command from the API
index (`find-api.ps1 -Code`). A code marked "in the engine" below is not a mistake in the game.

## Installing

### ENGINE_INSTALL_NOT_X64

The PC is not Windows x64.

**Fix:** Use a Windows x64 PC; there is no ARM64 package.

### ENGINE_INSTALL_DISK_SPACE

Less than about 4 GB is free on the drive.

**Fix:** Free some space, or install to another drive: `install.bat -InstallDir D:\EngineSdk`.

### ENGINE_INSTALL_DIR_NOT_WRITABLE

The install folder cannot be created.

**Fix:** Name a folder you can write: `-InstallDir %LOCALAPPDATA%\EngineSdk`.

### ENGINE_INSTALL_PATH_TOO_LONG

The SDK's files would pass Windows' 260-character limit there.

**Fix:** Use a short folder such as `C:\EngineSdk`.

### ENGINE_INSTALL_PACKAGE_MISSING

`engine-sdk-*.zip` or `distribution.json` is not beside install.bat.

**Fix:** Unpack the whole download into one folder and run install.bat there.

### ENGINE_INSTALL_PACKAGE_HASH

The inner zip differs from the one the installer was made with, usually a damaged download.

**Fix:** Download the package again.

### ENGINE_INSTALL_EXTRACT_FAILED

Unpacking stopped.

**Fix:** Check the free space, close programs that hold files in the install folder, and run install.bat again.

### ENGINE_INSTALL_PWSH_MISSING

PowerShell 7 is not installed; the SDK's scripts run in it.

**Fix:** Say yes when install.bat offers it, or install it from https://aka.ms/powershell and run install.bat again.

### ENGINE_INSTALL_PWSH_OLD

PowerShell 7 is older than 7.5.

**Fix:** Update it (`winget upgrade Microsoft.PowerShell`) and run install.bat again.

### ENGINE_INSTALL_PWSH_FAILED

PowerShell 7 is still not found after winget ran.

**Fix:** Open a new window and run install.bat again, or install it from https://aka.ms/powershell.

### ENGINE_INSTALL_DOTNET_MISSING

.NET SDK 10.0.403 is not found. The SDK accepts only this version.

**Fix:** Say yes when install.bat offers it, or install that exact version yourself.

### ENGINE_INSTALL_DOTNET_FAILED

Microsoft's dotnet-install did not finish.

**Fix:** Check the connection and run install.bat again, or install .NET SDK 10.0.403 yourself.

### ENGINE_INSTALL_OFFLINE

dot.net cannot be reached.

**Fix:** Connect to the internet, or install .NET SDK 10.0.403 by hand first.

### ENGINE_INSTALL_MSVC_MISSING

The Visual Studio C++ tools are not found. Only `engine release` (NativeAOT) needs them.

**Fix:** `install.bat -NativeAot`, or add "Desktop development with C++" in the Visual Studio Installer. Ignore it while developing.

### ENGINE_INSTALL_MSVC_FAILED

The C++ tools are still not found after winget ran.

**Fix:** Open the Visual Studio Installer and add "Desktop development with C++".

### ENGINE_INSTALL_VULKAN_MISSING

Windows has no Vulkan loader, so games cannot draw.

**Fix:** Install the current graphics driver from NVIDIA, AMD or Intel, then `install.bat -SelfTest`.

### ENGINE_INSTALL_VULKAN_NO_DEVICE

The Vulkan loader found no GPU. A remote desktop session may hide it.

**Fix:** Update the graphics driver, or try on the PC itself.

### ENGINE_INSTALL_VULKAN_OLD

No GPU offers Vulkan 1.3.

**Fix:** Update the graphics driver. A GPU too old for Vulkan 1.3 cannot run JS games.

### ENGINE_INSTALL_NUGET_OFFLINE

nuget.org cannot be reached; the first build of a JS game takes shaderc from there.

**Fix:** Connect, or allow https://api.nuget.org in the proxy, then `install.bat -SelfTest`.

### ENGINE_INSTALL_SELFTEST_SKIPPED

A prerequisite is missing, so the test game was not made.

**Fix:** Fix what the lines above name, then `install.bat -SelfTest`.

### ENGINE_INSTALL_SELFTEST_FAILED

The test game failed at the step the message names.

**Fix:** Read the end of the log it names. At `run` it is usually the graphics driver, at `build` the connection.

### ENGINE_INSTALL_NO_RELEASE

get.ps1 found no published SDK.

**Fix:** Look at https://github.com/unagiHuman/LLMGameEngine/releases, or build the SDK from source (README).

### ENGINE_INSTALL_DOWNLOAD_FAILED

get.ps1 could not download the package.

**Fix:** Check the connection and run it again, or download the zip from the releases page.

### ENGINE_INSTALL_DOWNLOAD_HASH

The download differs from the release's SHA256SUMS.txt. Nothing was run.

**Fix:** Run it again. If it repeats, a proxy may be changing the file.

## The engine command

### ENGINE_NOT_INSTALLED

The record of the installed SDK (`current.json`) is missing.

**Fix:** Run install.bat from the downloaded package.

### ENGINE_SDK_MISSING

The SDK's folder was moved or deleted.

**Fix:** Run install.bat again.

### ENGINE_GAME_PATH_LONG

The game's folder is so deep that builds would pass Windows' 260-character limit.

**Fix:** Use a short folder such as `C:\games\MyGame`.

### ENGINE_RELEASE_BUILD_FAILED

The native product did not build.

**Fix:** Read the log it names. "Platform linker" means the Visual Studio C++ tools: `install.bat -NativeAot`.

### ENGINE_RELEASE_SELF_TEST_FAILED

The product was built and failed `--self-test`. `deliverables\product` is unchanged.

**Fix:** Fix the error printed above; `engine check -Gpu` shows it faster.

### ENGINE_RELEASE_STATS_FAILED

The product stopped during its 10-second run. `deliverables\product` is unchanged.

**Fix:** Run the product from the folder named, and read its last lines.

### ENGINE_RELEASE_UNKNOWN

The output folder already holds a `product`, `stats.json`, `summary.txt` or `delivery.json` that is not an earlier passed release of this game, or the build is not a NativeAOT js-three product of it. Nothing was replaced; the message names the path.

**Fix:** Release into a new folder, or move what is there away.

### SDK_PATH_EMPTY

A path argument is empty.

**Fix:** Pass a path; in scripts, check that the variable is set.

### SDK_PATH_FILESYSTEM

A path is not on a disk (for example a registry path).

**Fix:** Pass a file system path.

### ENGINE_SDK_BINDING

The game manifest, project references and pinned SDK disagree.

**Fix:** Restore the original project, sdk-path.txt and matching SDK together.

### ENGINE_SDK_UNTRUSTED

The game points outside this installation's build folders or through a link.

**Fix:** Use the launcher that installed the game's SDK and restore the original relative path.

### ENGINE_SDK_HASH

The SDK manifest differs from its installation record.

**Fix:** Reinstall the matching release in a separate directory and restore the game's binding.

### ENGINE_INSTALL_SDK_CONFLICT

This build folder already contains a different or damaged SDK.

**Fix:** Keep that folder for inspection and install to a separate -InstallDir.

### ENGINE_INSTALL_COMPONENT_FAILED

An optional component could not be installed.

**Fix:** Check the preceding error and use the matching release ZIP.

### SDK_MODULE_MISSING

A game needs an unselected or missing helper.

**Fix:** Run `engine modules add <id>` in the game and restart the session with `engine dev update`.

### SDK_MODULE_LOCK

The declaration or lock is missing, changed or for another SDK.

**Fix:** Restore both engine.modules files from the same revision and use their pinned SDK.

### SDK_MODULE_GAME

This command requires a game with an add-on declaration and lock.

**Fix:** Run it in a modular js-three game. Legacy games use the whole addons pack.

### SDK_MODULE_UNAVAILABLE

This release does not provide the requested pack or catalog.

**Fix:** Check the pinned release with `engine modules list`.

### SDK_MODULE_HASH

An installed, extracted or copied helper differs from the manifest.

**Fix:** Restore the matching SDK and pack from the original release, then rebuild the game.

### SDK_MODULE_INCOMPLETE

Only some files of a pack are installed.

**Fix:** Resume with `engine modules add <pack> --source <folder-or-zip>` from the same release.

### SDK_MODULE_SOURCE

The optional archive could not be found.

**Fix:** Supply the matching ZIP or its folder with --source.

### SDK_MODULE_ARCHIVE_HASH

The ZIP size or digest differs from the release record.

**Fix:** Get an intact copy of the exact archive named in the error.

### SDK_MODULE_ENTRY

An archive entry has an invalid name, duplicates another entry or exceeds the declared size.

**Fix:** Use the original verified ZIP.

### SDK_MODULE_VERSION

The archive belongs to a different release, pack or manifest.

**Fix:** Use the archive distributed with this core.

### SDK_MODULE_EXTRA

The archive contains files outside its declared inventory.

**Fix:** Restore the original archive from the release.

### SDK_MODULE_LINK

The component store or installation path contains a link.

**Fix:** Install into a real folder without junctions or symbolic links.

### SDK_MODULE_DEPENDENCY

Another add-on needs this one, or an installation prerequisite is missing.

**Fix:** Remove the named dependents first. For csharp-web install csharp first.

### SDK_MODULE_UNKNOWN

The name is absent from the add-on catalog or is a pack name used for removal.

**Fix:** Check spelling and case with `engine modules list`. Only game add-ons can be removed.

### SDK_MODULE_BUNDLED

This SDK bundles its components without separate archives.

**Fix:** Reinstall from the original all-in-one distribution.

### SDK_MODULE_TARGET

The requested target is unknown or absent from the lock.

**Fix:** Use a declared target and restore the matching declaration and lock.

### JS_ANDROID_FONT_OUTLINE

Android could not return the outline of the text for the named font family.

**Fix:** Check the family name and that its font file is packaged with the game, or use another font.

### ANDROID_TOOL_MISSING

A tool that the Android build needs is missing or has the wrong version.

**Fix:** Install JDK 21 (JAVA_HOME), platforms/android-33 and build-tools/36.0.0 (ANDROID_HOME), and Node 24 on PATH, then reopen the terminal. See [Android prerequisites](distribution.md#build-an-android-debug-apk).

### ANDROID_UNSUPPORTED

The game or the command uses something the Android build does not support: custom C#, native dependencies, Windows-only options, or a file, asset format or import it cannot package.

**Fix:** Use a standard js-three launcher and core helpers. For body or animal poses, select `pose` from the matching add-ons ZIP. Android also supports its dependencies `character` and `animation`, and the `room` add-on. Check the reported file, exact path case, asset format and literal imports.

### ANDROID_CONFIG

A field of android.json is missing or invalid.

**Fix:** Check the named field. The optional `internet` field takes only `true` or `false` without quotes. Use the exact field names once each. Keep projectId and applicationId stable and use a positive integer versionCode at least as high as the previous build.

### ANDROID_ID_CHANGED

The applicationId differs from the one of this game's previous APK.

**Fix:** Restore the original applicationId to update that game. Give a separate game its own identity.

### ANDROID_ID_COLLISION

Another project already owns that applicationId.

**Fix:** Choose an unused lower-case reverse-domain ID in the new game's android.json before its first successful build.

### ANDROID_BUILD

The Windows preparation build failed.

**Fix:** Try engine build in this game and address the first reported error. The first shaderc restore requires NuGet access.

### ANDROID_COOK_GPU

Collecting or replaying the game's shaders on the Windows GPU failed.

**Fix:** Check the Windows Vulkan driver and run the indicated query with the specified frame count. Include late materials and menus in shader-package.json. Fix the first JS or shader error before rebuilding.

### ANDROID_SIGN

The debug key is missing, misplaced or not the one that signed the previous APK. A fresh key cannot update an installed app.

**Fix:** Check JAVA_HOME and restore the original debug key and protected password under the same Windows account. Compare the fingerprint with inspection.json.

### ANDROID_APK_INVALID

The package failed a manifest, payload, layout or signature check. Editing the APK invalidates its signature.

**Fix:** Keep the previous product, verify the matching SDK and tools, then rebuild.

### ANDROID_BUSY

Another build is using this application ID or game.

**Fix:** Wait for the other build to finish.

### ANDROID_OUTPUT

The output directory holds unrecognized files or links, or the previous APK does not match its inspection.json.

**Fix:** Check the previous APK and inspection.json together. Preserve both in a safe backup before moving unrecognized files out of the output directory. Use local directories without links.

### SDK_MODULE_CATALOG_HASH

The add-on catalog differs from the SDK manifest.

**Fix:** Reinstall the matching core and its original modules.json.

### SDK_MODULE_REQUEST

The game declaration has an invalid schema, field or list.

**Fix:** Restore engine.modules.json and its lock from the same revision.

### SDK_MODULE_INCLUDE

A declared extra source path is invalid.

**Fix:** Restore the locked declaration with relative paths under src/ and no parent segments.

### SDK_MODULE_NOT_SELECTED

The game does not directly select the requested add-on.

**Fix:** Check the direct selections with `engine modules list`.

### SDK_MODULE_IN_USE

A source file or game feature still uses an add-on that removal would drop.

**Fix:** Remove the use at the reported file and line, or explicitly add a dependency you want to keep. Then retry removal.

### SDK_MODULE_HOST

The macOS js-three core was asked for from an SDK that is not the osx-arm64 SDK with its one `macos-arm64` component.

**Fix:** Use the SDK built for Apple silicon.

### SDK_COMPONENT_MISSING

A shared part of the SDK (native build libraries) is not in `components`.

**Fix:** For Windows products, get the matching windows-native ZIP (about 255 MB) and run `engine modules add windows-native --source D:\Downloads` in the game folder.

### SDK_COMPONENT_HASH

A shared part of the SDK was changed or damaged.

**Fix:** Keep the damaged folder aside. Restore the matching part from its original ZIP with `engine modules add windows-native --source D:\Downloads` or reinstall the matching all-in-one package.

### SDK_COMPONENT_LINK

A shared part of the SDK is a symbolic link or junction.

**Fix:** Keep the SDK in a real folder; install it again.

### SDK_COMPONENT_PIN

`binary-sdk.json` names a part wrongly.

**Fix:** Install the SDK again.

### SDK_BINARY_MANIFEST_HASH

`binary-sdk.json` was changed after the SDK was made. SDK files are not edited in place.

**Fix:** Install the SDK again.

### SDK_BROWSER_REQUIRED

A C# browser (Wasm) build was asked for; this SDK has no browser parts.

**Fix:** For a three.js game use `engine web <folder>`, which does not need them.

## Building and checking

### GAME_CHECK_BINDING

The game belongs to another SDK than the one that ran the check.

**Fix:** Run `engine check` with the SDK the game names in `game-sdk-manifest.json`.

### GAME_CHECK_OUTPUT_EXISTS

The check's output folder exists already.

**Fix:** Name a new folder, or leave the option out.

### GAME_CHECK_TIMEOUT

A stage did not end in time.

**Fix:** Read that stage's log; a page that never finishes loading is the usual cause.

### GAME_CHECK_GPU_UNSUPPORTED

This template has no GPU check of its own.

**Fix:** Run the check without `-Gpu`.

### GAME_PRODUCT_LOCK_CHANGED

A package lock file changed while the game was building.

**Fix:** Build again and do not change packages meanwhile.

### GAME_PRODUCT_SOURCE_CHANGED

A game file changed while the game was building.

**Fix:** Build again; stop editors or tools that write into the game's folder.

### GAME_PRODUCT_SOURCE_LINK

The game's folder contains a symbolic link or junction.

**Fix:** Replace it with real files.

### GAME_DEV_LOCK_RUNTIME

A plain `dotnet build` wrote a lock file without the win-x64 part.

**Fix:** Delete `packages.binary-coreclr.lock.json` and `obj/`, then start again. Use `engine build`, not `dotnet build`.

### JS_TYPE

The types of a `.ts` file do not hold. The line names file, line, column and TypeScript's own code.

**Fix:** Correct that line. For rules of your own put a `tsconfig.json` with `compilerOptions` in the game's folder (`strict` is on without one).

### JS_TYPES_FAILED

`engine check` found wrong types in the game's TypeScript.

**Fix:** Correct the JS_TYPE lines printed above it. The game may still run: the engine does not need the types.

### JS_TYPESCRIPT_FAILED

The TypeScript of the pages could not be finished for the product.

**Fix:** See the lines printed above it.

### JS_TYPESCRIPT_TOOLS

The exe was started without the SDK's TypeScript tool, and a `.ts` file uses `enum`, `namespace` or parameter properties.

**Fix:** Use `engine build` or `engine dev`.

### JS_PLUGIN_ARGUMENTS

A plugin's function got other arguments than `plugin.json` names.

**Fix:** Pass them in that order: a number for `number`, a `Float32Array` for `f32`, a `Float64Array` for `f64`, an `Int32Array` for `i32`, a `Uint32Array` for `u32`, a `Uint8Array` for `u8`.

### JS_PLUGIN_BUILD

The C# or C of a plugin does not compile.

**Fix:** Correct the compiler's lines above it. C# needs `public static class Plugin` with a `public static double` method for each name in `plugin.json`; C needs a `double` function. An error in `Exports.cs` or `exports.c` means that the arguments do not match `plugin.json`.

### JS_PLUGIN_CHECK

The page failed while `engine check` or `engine release` ran it with its plugins.

**Fix:** See the lines below it.

### JS_PLUGIN_DIFFERENT

The plugin and its TypeScript version give different results. The TypeScript version is right.

**Fix:** Calculate in `double` and round to `float` only when storing, in the same order of steps. `Math.sin` and its kind may differ in the last digit: then set `"tolerance": 1e-6` in `plugin.json`.

### JS_PLUGIN_FAILED

The C# of a plugin threw an exception.

**Fix:** Correct it. An index outside of an array is the usual reason.

### JS_PLUGIN_FUNCTION

`plugin.json` does not name that function, or the library is older than it.

**Fix:** Add the function, then run `engine build` or `engine dev update`.

### JS_PLUGIN_LOAD

The library of a plugin is not in the product, or does not fit this machine.

**Fix:** Run `engine build`, `engine dev update` or `engine release` again.

### JS_PLUGIN_NOT_COMPARED

The page's first 120 frames never call that function, so nobody compared it with the TypeScript version.

**Fix:** Call it once at the start with a small example, or compare it in a scene of `ios.json`.

### JS_PLUGIN_SCRIPT

`plugin()` was called without the TypeScript version.

**Fix:** Pass it as the third argument. Browsers run it, and `engine check` compares with it.

### JS_PLUGIN_SCRIPT_ONLY

The Windows SDK does not build `plugins/` yet.

**Fix:** Nothing to do: the TypeScript versions run.

### JS_PLUGIN_SETTINGS

A folder in `plugins/` or its `plugin.json` is not right.

**Fix:** Do what the line says.

### JS_PLUGIN_TOOLS

A plugin in C needs a compiler.

**Fix:** Run `xcode-select --install`, or write the plugin in C#.

### JS_COMPUTE_FAILED

A `.compute.ts` file did not convert.

**Fix:** Fix the lines printed above it.

### JS_PACKAGES_FAILED

An npm package the page imports cannot be used.

**Fix:** See the JS_PACKAGE_ lines printed above it.

### JS_SHADER_PACKAGE_FAILED

The run that collects shaders did not pass the self-test.

**Fix:** Fix the error above; try the page with that query in `engine dev`.

### JS_TOOL_BUILD_FAILED

The product for the tool (effect, languages) did not build.

**Fix:** Fix the build output above.

## Development session

### JS_DEV_RUNNING

A session already runs for this game.

**Fix:** Use `engine dev iterate`, `status`, `update` or `stop`.

### JS_DEV_NOT_RUNNING

There is no session.

**Fix:** `engine dev` starts one.

### JS_DEV_BUILD_FAILED

The game did not build.

**Fix:** Fix the build output above and start again.

### JS_DEV_START_FAILED

The game exited before its page loaded.

**Fix:** Fix the errors printed above.

### JS_DEV_START_TIMEOUT

The page did not load within 120 seconds.

**Fix:** Read the log it names; look for an `await` at the top of a module that never ends.

### JS_DEV_STATUS_UNREADABLE

The session's status file could not be read.

**Fix:** Try again; if it repeats, `engine dev stop` and start.

### JS_DEV_CAPTURE_FAILED

The session could not write the picture.

**Fix:** Read the reason in the message.

### JS_DEV_CAPTURE_TIMEOUT

The session did not answer within 30 seconds; the page is probably in an endless loop.

**Fix:** Look for a loop without an end in the last edit; `engine dev stop` and start.

### JS_DEV_STOP_KILLED

The window did not close within 15 seconds and was ended.

**Fix:** Nothing is needed once. If it repeats, look for a long loop in the page.

### JS_DEV_PART

`engine dev -Part` names a part that `src/parts.json` does not have, or the game has no parts.

**Fix:** Use one of the names in the message.

### JS_DEV_QUERY

`-Part` or `-Query` was given where it does nothing, or the query has spaces or quotation marks.

**Fix:** `engine dev -Part enemies`, or `engine dev -Query "?level=3"`; write a space as `%20`.

### JS_DEV_COMMAND

JS games do not have this dev command.

**Fix:** Use `start`, `iterate`, `status`, `update`, `stop` or `offload`.

### JS_GAME_RELOAD_FAILED

The saved page did not load. The previous page keeps running.

**Fix:** Fix the file and line in the message and save again.

### JS_GAME_DEV_HTML

The page is outside `src/`, which the reload watches.

**Fix:** Move the page under `src/`.

### JS_GAME_DEV_SOURCE_MISSING

The game's source folder is not where the session expects it.

**Fix:** Start the session from the game's folder.

### JS_GAME_DEV_BUNDLE

`--dev` was combined with a bundled page.

**Fix:** Use one of them.

### JS_GAME_DEV_READ

A saved file of the page could not be read, often because an editor still held it. The page before it stays, and the session tries again by itself.

**Fix:** If it stays, close what holds the file or correct its permissions.

## Starting a game and its page

### JS_GAME_ARGUMENT

A command-line argument of the game is unknown or has a wrong value.

**Fix:** Correct it as the message says.

### JS_GAME_HTML_MISSING

The page file is not there.

**Fix:** Check `src/index.html`, and large and small letters in the name.

### JS_GAME_LOAD_FAILED

The page did not load. The lines below it give the script error.

**Fix:** Fix the first error with a file and line.

### JS_GAME_NO_ENTRY

The page has no `<script>` to run.

**Fix:** Add `<script type="module" src="./index.js"></script>`.

### JS_GAME_NO_WEBGL2_CANVAS

A picture was asked for and the page has drawn no WebGL2 canvas.

**Fix:** Create the `WebGLRenderer` while the page loads, and render at least once.

### JS_GAME_FAILED

A script error stopped the game.

**Fix:** Fix the error in the message; `engine dev` also shows the file and line.

### JS_GAME_FRAME_FAILED

An error was thrown while a frame was running.

**Fix:** Fix the error in the message.

### JS_GAME_EVENT_FAILED

An error was thrown while the page handled an event.

**Fix:** Fix the error in the message.

### JS_GAME_CLOSE

An error happened while the game was closing.

**Fix:** Usually harmless; look at `beforeunload` and `pagehide` handlers.

### JS_GAME_SHADERS_MISSING

The product lacks the engine's fixed shaders.

**Fix:** Copy the whole product folder, not only the exe.

### JS_GAME_SETUP_ONLY

C# set a page global after the game started.

**Fix:** Set it in `JsGameOptions.Setup`.

### JS_GAME_PRESENT_PATH_FALLBACK

The faster way to show frames is not available here; the usual one is used.

**Fix:** Nothing is needed.

### JS_GAME_SHADER_PACKAGE_NOT_USED

The shaders stored in the product were not used, so they are translated at the start (slower).

**Fix:** Build the product again on this SDK.

### JS_SCRIPT_LOAD_FAILED

A script of the page did not load.

**Fix:** Check the path (large and small letters count) and the error after it.

### JS_MODULE_LOAD_FAILED

A module did not load.

**Fix:** Fix the file and line in the message.

### JS_MODULE_LOAD_TIMEOUT

A module did not finish loading.

**Fix:** Look for an `await` at the top of a module that never ends.

### JS_LIBNODE_MISMATCH

Another libnode.dll is already loaded in the process.

**Fix:** Remove the other copy, or the plug-in that brings it.

## Recorded input (`--input-replay`)

### JS_GAME_INPUT_REPLAY_MISSING

The recording file is not there.

**Fix:** Check the path.

### JS_GAME_INPUT_REPLAY_VERSION

The file does not say `version: 1`.

**Fix:** Write `"version": 1`.

### JS_GAME_INPUT_REPLAY_MODE

The option was used without `--capture` or `--self-test`.

**Fix:** Add one of them.

### JS_GAME_INPUT_REPLAY_TYPE

An event has an unknown type.

**Fix:** Use one of the types in the message.

### JS_GAME_INPUT_REPLAY_FIELD

An event lacks a field.

**Fix:** Add the field named.

### JS_GAME_INPUT_REPLAY_ORDER

The events are not in the order of their frames.

**Fix:** Sort them by `frame`.

### JS_GAME_INPUT_REPLAY_LIMIT

There are more than 4096 events.

**Fix:** Shorten the recording; drop most `pointerMove` events.

## HTML, CSS and text

### JS_UI_CSS_UNSUPPORTED

A CSS property or value is not drawn by the engine. The rest of the rule works.

**Fix:** Use a supported one (docs/js-backend.md), or draw it another way.

### JS_UI_CSS_LOAD_FAILED

A style sheet did not load. Only files beside the page are read.

**Fix:** Copy it into `src` and link it with a relative path.

### JS_UI_SELECTOR_UNSUPPORTED

A selector is not known, so its whole rule is not applied.

**Fix:** Use a class instead.

### JS_UI_ELEMENT_UNSUPPORTED

An element is not drawn.

**Fix:** Use a supported element, a picture or a canvas.

### JS_UI_LINK_UNSUPPORTED

A link to another page is not opened; only `#id` links work.

**Fix:** Handle the click in a script.

### JS_UI_SCROLL_UNSUPPORTED

The page is higher than the window, and the page itself does not scroll here.

**Fix:** Put the content into an element with `overflow: auto`.

### JS_UI_QUAD_LIMIT

The HTML has more boxes and letters than can be drawn in one frame.

**Fix:** Show less at once; draw long lists in parts.

### JS_DOCUMENT_WRITE_UNSUPPORTED

`document.write()` has no place here.

**Fix:** Use `createElement` and `append`.

### JS_FORM_INVALID

A form was not submitted because a field is not valid. The engine draws no message; the field gets the focus.

**Fix:** Show your own message (`reportValidity`, `:invalid`), or set `novalidate`.

### JS_FORM_SUBMIT_UNSUPPORTED

A form was submitted without `preventDefault()`. A browser would load a page; here nothing happens.

**Fix:** Call `event.preventDefault()` in the `submit` handler and read the fields there.

### JS_PROMPT_UNSUPPORTED

`prompt()` answers null here.

**Fix:** Use an `<input>` in a `<dialog>`.

### JS_MESSAGE_BOX

`alert()` or `confirm()` was called where no box can be shown (a capture or a test); confirm answers false.

**Fix:** Use a `<dialog>` in the page.

### JS_TEXT_INPUT_UNSUPPORTED

Text fields take no text from this window; that is built for Windows only.

**Fix:** Offer a choice instead of typing on this platform.

### JS_POINTER_LOCK_UNSUPPORTED

This window cannot lock the pointer.

**Fix:** Check `pointerlockerror` and offer another way to look around.

### JS_FULLSCREEN_UNSUPPORTED

This window does not go fullscreen.

**Fix:** Check `document.fullscreenEnabled` before showing the button.

### JS_FONT_FALLBACK

The PC has none of the fonts in the list; a sans-serif font is used.

**Fix:** Put a font file into `src` and use `@font-face`.

### JS_FONT_FACE_INVALID

An `@font-face` lacks `font-family` or `src`.

**Fix:** Add both.

### JS_FONT_INVALID

A font file is damaged or is not a font.

**Fix:** Use a TTF, OTF, WOFF or WOFF2 file that opens elsewhere.

### JS_FONT_SOURCE_UNSUPPORTED

No source of the font can be read.

**Fix:** Give `url()` of a TTF, OTF, WOFF or WOFF2 file.

### JS_FONT_UNSUPPORTED

The font uses something the engine does not draw; the engine's font is used.

**Fix:** Try another file of the font (a static TTF).

### JS_FONT_MISSING

macOS has no font of that name.

**Fix:** Put a font file into `src` and use `@font-face`.

## Pictures, sound and video

### JS_IMAGE_LOAD_FAILED

A picture did not load.

**Fix:** Check the path (large and small letters count) and that the file opens elsewhere.

### JS_SVG_TEXTURE_SIZE

An SVG without a size is used as a texture. It works here, but a browser uploads nothing.

**Fix:** Give the `<svg>` a `width` and a `height`.

### JS_AUDIO_UNSUPPORTED

`JS_AUDIO_UNSUPPORTED_<name>`: a node or method of Web Audio that the engine does not have.

**Fix:** Use another node, or play the finished sound from a file.

### JS_MEDIA_UNSUPPORTED

`JS_MEDIA_UNSUPPORTED_<name>`: a part of `<audio>` or `<video>` that the engine does not have.

**Fix:** Check for it before use, and do without it here.

### JS_MEDIA_LOAD_FAILED

A sound or video did not load.

**Fix:** Check the path and the format.

### JS_MEDIA_DECODE_FAILED

A sound or video could not be decoded.

**Fix:** Convert it (for example to H.264 and AAC in MP4).

### JS_MEDIA_PARTLY

A part of the file (picture or sound) cannot be played; the rest plays.

**Fix:** Convert that part to H.264 or AAC.

### JS_MEDIA_PITCH

`preservesPitch` has no effect: the pitch follows `playbackRate`.

**Fix:** Keep `playbackRate` at 1, or accept it.

## Network and stored data

### JS_FETCH_NETWORK

A request did not reach the server.

**Fix:** For an Android APK check `inspection.json`. If internet is off and the game needs it, set `"internet": true` in `android.json`, rebuild and install the new APK. A warning during packaging can also come from a dynamic local read. If enabled, check the address, connection, server certificate chain and hostname. Handle errors in the game. Keep certificate verification enabled.

### JS_FETCH_NOT_FOUND

A file of the game is not there.

**Fix:** Check the path; large and small letters count.

### JS_NETWORK_BROWSER

The request works here, but a browser would refuse it.

**Fix:** Fix it on the server (CORS) before a browser build.

### JS_NETWORK_CERTIFICATES

The system's certificates could not be read; `https` may fail.

**Fix:** Check Windows' certificate store.

### JS_EVENT_SOURCE

The server's answer is not an event stream.

**Fix:** It must answer 200 with `text/event-stream`.

### JS_XHR_SYNC

A synchronous XMLHttpRequest is not supported.

**Fix:** Use `fetch`, or leave out the third argument of `open`.

### JS_XHR_RESPONSE_TYPE

This `responseType` is not supported.

**Fix:** Use `text`, `json`, `arraybuffer` or `blob`.

### JS_URL_HOST_UNSUPPORTED

A host name has letters outside ASCII (iPhone).

**Fix:** Write it in its `xn--` form.

### JS_STORAGE_ID_INVALID

`StorageId` is not a usable folder name.

**Fix:** Use 1 to 100 letters without `<>:"/\|?*`, not ending in a space or a dot.

### JS_STORAGE_IN_USE

Another copy of the game is running; this one reads the saved values and does not save.

**Fix:** Close the other copy.

### JS_STORAGE_CORRUPT

The saved localStorage file is damaged. The damaged file is kept beside it.

**Fix:** Nothing is needed; the message says what was recovered.

### JS_STORAGE_READ_FAILED

localStorage could not be read. It works, but is not saved.

**Fix:** Check that the folder can be written.

### JS_STORAGE_WRITE_FAILED

localStorage could not be written. The next change tries again.

**Fix:** Check the free space and other programs that hold the file.

### JS_STORAGE_VERSION

localStorage was written by a newer engine and is not saved now.

**Fix:** Run the newer build of the game.

## npm packages

### JS_PACKAGE_MISSING

The page imports something that is not in `node_modules`, or a file that is not there.

**Fix:** `npm install <name>` in the game's folder, or correct the path.

### JS_PACKAGE_NODE_ONLY

The package uses a part of Node.js, which browsers and iPhones do not have.

**Fix:** Use a package made for browsers.

### JS_PACKAGE_NOT_SCRIPT

The import names a file that is not JavaScript or JSON.

**Fix:** Link style sheets with `<link>`; load other files with `fetch`.

### JS_PACKAGE_NO_ENTRY

The package names no file for a page.

**Fix:** Import a file of it by its path, or use another package.

### JS_PACKAGE_REQUIRE

The package calls `require` for something a page does not have.

**Fix:** Use its ES module build, or another package.

### JS_PACKAGE_WORKER

A worker imports a package by name. That works here, but not in a browser.

**Fix:** Import a relative path in the worker.

### JS_PACKAGE_TOOLS

The exe was started without the SDK's package tool.

**Fix:** Use `engine build` or `engine dev`.

### JS_BUILTIN_UNSUPPORTED

A part of Node.js was asked for on the iPhone, which has none.

**Fix:** Use what browsers have.

## Browser build (`engine web`)

### JS_WEB_TEMPLATE

The game is not a JS game.

**Fix:** `engine web` takes js-three games.

### JS_WEB_OUTPUT_EXISTS

The folder exists already.

**Fix:** Name a new folder.

### JS_WEB_BUILD_FAILED

The game did not build.

**Fix:** Fix the build output above.

### JS_WEB_HTML_MISSING

The page is not in the product.

**Fix:** Check `-Html`, for example `src/index.html`.

### JS_WEB_HTML_OUTSIDE

`-Html` names a page outside `src`.

**Fix:** Name a page in `src`.

### JS_WEB_NO_SCRIPT

The page has no `<script>`.

**Fix:** Name the page of the game with `-Html`.

### JS_WEB_FILE_MISSING

The page loads a file that is not in the folder, or whose name differs in large and small letters.

**Fix:** Correct the name; if the file was left out on purpose, take it along with `-Include`.

### JS_WEB_IMPORT

A script imports a name a browser cannot find.

**Fix:** Add it to the page's import map as the message shows.

### JS_WEB_IMPORT_MAP

The page's import map is not JSON.

**Fix:** Look for a comma too many or a comment in it.

### JS_WEB_PACKAGES

A browser cannot load a package the game imports.

**Fix:** See the lines below it.

### JS_WEB_ENGINE_ONLY

The page imports `engine/physics`, which a browser does not have.

**Fix:** Use a physics package from npm for the browser.

### JS_WEB_EXTERNAL

The page loads a file from another server; the game stops when that one does.

**Fix:** Put the file into `src`.

### JS_WEB_PUBLIC_FOLDER

Files in `public` are in no build.

**Fix:** Move them into `src`.

### JS_WEB_PRODUCT_OLD

The game changed after the product was built.

**Fix:** Build it again, or leave `-Product` out.

### JS_WEB_PRODUCT_OTHER

`-Product` is the product of another game.

**Fix:** Name this game's product.

### JS_WEB_PRODUCT_RECEIPT

`-Product` is not a folder that `engine build` made.

**Fix:** Name such a folder, or leave the option out.

### JS_WEB_MODULE

A selected add-on has no Web implementation, or one of its files cannot be exported or is missing from the SDK. The message names it.

**Fix:** Remove the add-on from the game's modules for the Web build; if a file is missing, restore the SDK.

### JS_PRODUCT_LEFT_OUT

A line of the build, not a failure: files under `src` that did not go into the product, such as notes, source maps, keys and art originals. The Web build says `JS_WEB_LEFT_OUT`.

**Fix:** Nothing, unless the game loads one of them; then name it with `-Include 'src/path'`.

## WebGL2 and shaders

### WEBGL2_COMMAND_REFUSED

A WebGL2 call is an error there too, and does nothing.

**Fix:** Correct the call as the message says; the browser's console shows the same error.

### WEBGL2_BLOCK_WITHOUT_BUFFER

A shader reads a uniform block to which no large enough buffer is bound, so nothing is drawn.

**Fix:** Bind a buffer of its size before the draw.

### WEBGL2_BUFFER_BINDING_POINT

`bindBufferBase` or `bindBufferRange` got a wrong target or index.

**Fix:** Use an index in the range of the message.

### WEBGL2_COLOR_ATTACHMENT_LIMIT

A framebuffer has more colour textures than the limit.

**Fix:** Use fewer, or pack values together.

### WEBGL2_DRAW_BUFFERS_INVALID

`drawBuffers` got a value that is not allowed at that place.

**Fix:** Entry n is `NONE` or `COLOR_ATTACHMENTn`; the canvas takes `[BACK]` or `[NONE]`.

### WEBGL2_DRAW_BUFFERS_LIMIT

`drawBuffers` got too many entries.

**Fix:** Use fewer textures.

### WEBGL2_DRAW_BUFFER_OUTPUT_TYPE

The shader writes whole numbers where the texture holds fractions, or the other way.

**Fix:** Make the output's type fit the texture's format.

### WEBGL2_DRAW_BUFFER_WITHOUT_OUTPUT

The render target has a texture that the shader does not write, so nothing is drawn.

**Fix:** Write every output (`layout(location = n) out`), or draw this object into another target.

### WEBGL2_DISCARDED_TARGET_READ

A render target is read after its contents were given up.

**Fix:** Draw it before reading, or remove `invalidateFramebuffer`. Harmless when the value is not used.

### WEBGL2_READ_BUFFER_INVALID

`readBuffer` got a value that is not allowed.

**Fix:** Use an attachment the framebuffer has.

### WEBGL2_UNIFORM_LENGTH

A uniform got the wrong number of values and was not set.

**Fix:** Pass a whole number of vectors or matrices.

### WEBGL2_PROGRAM_LIMIT

65535 shader programs were made.

**Fix:** Look for a material that is made in every frame; keep and reuse it.

### WEBGL2_SHADER_PACKAGE_MISSING

The file with the stored shaders is not there (iPhone).

**Fix:** Build the app again with its shader package.

### WEBGL2_SHADER_PACKAGE_REFUSED

The file with the stored shaders is damaged, or it changed while the game runs.

**Fix:** Start the game again; if it repeats, build again.

### WEBGL2_SHADER_PACKAGE_REQUIRED

An iPhone cannot translate shaders.

**Fix:** Make the package on a Mac and set `WebGl2BackendOptions.ShaderPackage`.

### WEBGL2_SHADER_PACKAGE_SPIRV

A translated shader is damaged, so it cannot be put into `shaders.pkg`.

**Fix:** Delete the folder given with `--shader-cache` and collect the shaders again.

### WEBGL2_SHADER_NOT_PACKAGED

The app (iPhone) needs a shader that was not seen when its package was made.

**Fix:** Run the game on the Mac to the scene that uses it (`--query` or `--frames` of `eng/ios/build-js-game-package.sh`), make the package again and build. That script plays the game with the collected shaders only and stops with `JS_SHADER_MISSING` when one is not there.

### WEBGL2_UPSCALE

The upscaler or its sharpness is not valid.

**Fix:** The sharpness is 0 to 1.

### WEBGL2_UPSCALE_WHOLE_FRAME

Upscaling was asked for without `DrawsWholeFrame`.

**Fix:** Set `DrawsWholeFrame`, when the page really draws every pixel in each frame.

### JS_GL_CONTEXT_ATTRIBUTE

A warning: the page asked for a context with `depth: false` or `premultipliedAlpha: false`. Here both are always true.

**Fix:** Leave them out, and write premultiplied colours to a transparent canvas.

## Motion vectors and upscaling (`engine/motion`)

### JS_MOTION_TARGET

`motionOf` got an unsuitable target.

**Fix:** Pass a RenderTarget with one texture and `samples: 0`.

### JS_UPSCALE_CAMERA

`upscalerOf` works with a PerspectiveCamera only.

**Fix:** Use one, or leave the upscaler out.

### JS_UPSCALE_DEPTH

The renderer uses a logarithmic depth buffer.

**Fix:** Turn `logarithmicDepthBuffer` off.

### JS_UPSCALE_TARGET

The target lacks what the upscaler reads.

**Fix:** Pass a RenderTarget with `HalfFloatType` and a `depthTexture`.

### ENGINE_MOTION_PROGRAM

A shader writes no motion, so its objects may smear when upscaled.

**Fix:** Follow the reason in the message; usually a hand-written vertex shader.

### ENGINE_UPSCALE_TARGETS

Colour, depth and motion have different sizes, or the output is unsuitable.

**Fix:** Give the three one size, no larger than an RGBA16F output.

### JS_RESOLUTION_RANGE

The least and most resolution are not in order.

**Fix:** 0 < least <= most.

### JS_SCREEN_RESOLUTION_IGNORED

The resolution was lowered, but the page draws as many pixels as before.

**Fix:** In the `resize` handler call `renderer.setPixelRatio(devicePixelRatio)` and `renderer.setSize(innerWidth, innerHeight)`.

### JS_MOTION_DISPOSE

A line for the engine's own check, written at the end when the environment variable `ENGINE_JS_CHECK_MOTION` is `1`: how many vertex copies motion vectors made and how many were kept.

**Fix:** Nothing. `kept` other than 0 is a fault of the engine: report it.

## GPU compute (`.compute.ts`)

### JS_COMPUTE_CONVERT

TypeScript in a kernel file is wrong or cannot run on the GPU.

**Fix:** Fix the line in the message; kernels use numbers and typed arrays only.

### JS_COMPUTE_OUTPUT_EXISTS

A hand-written file stands where the build writes its own.

**Fix:** Delete or rename it.

### TS2CS

`TS2CS_<name>`: a construct of TypeScript that cannot be converted (kernels and `offload`). The message gives the file and line.

**Fix:** Write it with numbers, typed arrays and plain loops, or leave that method in JavaScript.

### JS_COMPUTE_TOOLS

The exe was started without the SDK's compute tool.

**Fix:** Use `engine build` or `engine dev`.

### JS_COMPUTE_KERNEL

`run` did not get a kernel.

**Fix:** Pass `kernels.<name>` imported from a `.compute.js` file.

### JS_COMPUTE_RENDERER

The renderer is not ready.

**Fix:** `await renderer.init()` before `computeOf(renderer)`.

### JS_COMPUTE_UNAVAILABLE

The browser has no WebGPU.

**Fix:** Do the work in JavaScript there, or say that the game needs WebGPU.

### JS_COMPUTE_BUFFER

A buffer was made from something that cannot be on the GPU.

**Fix:** Pass a typed array of 4-byte numbers with at least one element.

### JS_COMPUTE_BUFFERS

A kernel got an array it does not have.

**Fix:** Use the names in the message.

### JS_COMPUTE_PARAMS

A kernel lacks a number.

**Fix:** Pass the parameter named.

### JS_COMPUTE_COUNT

One run has too many elements.

**Fix:** Split it, with a parameter such as `first`.

### JS_COMPUTE_SHARE

`share()` was used with a WebGLRenderer.

**Fix:** Use `WebGPURenderer`, or `THREE.GLBufferAttribute` as the message shows.

### JS_COMPUTE_DISPOSED

A kernel was used after `dispose()`.

**Fix:** Dispose only when the last run is done.

### JS_COMPUTE_GLSL

The converted kernel did not compile on the GPU.

**Fix:** Simplify the kernel around the line named.

### JS_COMPUTE_WGSL

The converted kernel did not compile in the browser.

**Fix:** Simplify the kernel around the line shown.

### JS_COMPUTE_LOST

The browser took the GPU away.

**Fix:** Load the page again; give each run less work if it repeats.

## Physics (`cannon-es`)

### JS_PHYSICS_NOT_ENABLED

The game's program does not turn the engine's physics on.

**Fix:** SDK games have it; in your own host call `JsPhysics.Enable()`.

### JS_PHYSICS_ARGUMENT

`--physics-threads` is outside 1 to 64.

**Fix:** Pass a number in that range.

### JS_PHYSICS_BODY_ALLOW_SLEEP

`body.allowSleep = false` keeps everything it touches awake (slower).

**Fix:** Use it for few bodies only.

### JS_PHYSICS_VARIABLE_STEP

`world.step` got a varying time; it is split into fixed steps.

**Fix:** Use `world.fixedStep()`.

### JS_PHYSICS_JOINT_BODY

A joint holds a plane or a mesh, or a body that is not in the world.

**Fix:** Add both bodies first and use a box, sphere, cylinder or convex shape.

### JS_PHYSICS_JOINT_WORLD

A constraint belongs to another world.

**Fix:** Add it to the world of its bodies.

### JS_PHYSICS_UNSUPPORTED

`JS_PHYSICS_UNSUPPORTED_<name>`: a part of cannon-es that the engine's physics does not have. It stops where it is used instead of behaving differently.

**Fix:** Follow the message; [js-backend.md](js-backend.md#physics-cannon-es-on-softstep-j24) lists what differs.

### JS_PHYSICS_UNSUPPORTED_DYNAMIC_MESH

A Trimesh or Heightfield moves. Meshes are fixed here.

**Fix:** Use boxes, spheres or a ConvexPolyhedron for moving things.

### JS_PHYSICS_UNSUPPORTED_MESH_TRIGGER

A mesh is a trigger.

**Fix:** Use a box or a sphere as the trigger.

### JS_PHYSICS_UNSUPPORTED_MATERIAL_COUNT

One world has too many materials.

**Fix:** Share materials between bodies.

### SOFT_CONVEX_FACE

A ConvexPolyhedron got no faces or vertices of the right kind.

**Fix:** Pass `{vertices: Vec3[], faces: number[][]}`.

### SOFT_MESH_VERTEX_COUNT

The rows of a Heightfield have different lengths.

**Fix:** Give every row the same number of heights.

### SOFT_MESH_TRIANGLE_COUNT

A Trimesh has no triangles, too many, or an incomplete one.

**Fix:** Give three indices for each; split a large mesh.

## Moving work to C# (`engine dev offload`)

### JS_OFFLOAD_COMMAND

The offload command is unknown.

**Fix:** `offload scan`, `add`, `remove` or `check`.

### JS_OFFLOAD_SPEC

The method is not named as it must be.

**Fix:** `offload add ts/school.ts:School.step`.

### JS_OFFLOAD_NODE

Node.js is not found.

**Fix:** Install it, or pass `-Node <node.exe>`.

### JS_OFFLOAD_TYPESCRIPT

The game has no TypeScript package; nothing is downloaded.

**Fix:** `npm install --save-dev typescript` in the game's folder.

### JS_OFFLOAD_TSCONFIG

`tsconfig.json` cannot be read.

**Fix:** Fix the error in the message.

### JS_OFFLOAD_TSC

The JavaScript files are older than their TypeScript.

**Fix:** Run `tsc`, then the command again.

### JS_OFFLOAD_REFUSED

The method cannot be converted; the message says why.

**Fix:** Change that part of the method, or leave it in JavaScript.

### JS_OFFLOAD_TYPE

A value is not of the type TypeScript names.

**Fix:** Correct the type or the value.

### JS_OFFLOAD_RANGE

A converted loop runs too often.

**Fix:** Look at the loop's end value.

### JS_OFFLOAD_JSON

`offload/offload.json` is not of the expected form.

**Fix:** Restore it from version control, or add the methods again.

### JS_OFFLOAD_NOT_BUILT

The build has no C# for the method; it runs as JavaScript.

**Fix:** Build the game.

### JS_OFFLOAD_STALE

The source changed after the conversion; the method runs as JavaScript.

**Fix:** Add it again with the command in the message.

### JS_OFFLOAD_MISSING

The converted class or method is not on the page; it runs as JavaScript.

**Fix:** Check that the module still exports the class.

### JS_OFFLOAD_BUILD_FAILED

The game did not build.

**Fix:** Fix the build output above.

### JS_OFFLOAD_CHECK_NOT_RUN

The page ended before the comparison was made.

**Fix:** Fix the page's error above; the page must call the method.

### JS_OFFLOAD_SCAN_FAILED

The page ended before the times were taken.

**Fix:** Fix the page's error above.

### JS_OFFLOAD_ARGUMENT

`--offload-mode` is neither on nor off.

**Fix:** Pass `on` or `off`.

## Many copies, large worlds and hidden things

### JS_INSTANCED_LOD_LEVELS

An InstancedLod has no levels, or more than 8.

**Fix:** Give 1 to 8.

### JS_INSTANCED_LOD_LEVEL

A level lacks its geometry or material.

**Fix:** Give both.

### JS_INSTANCED_LOD_PIXELS

The `pixels` of the levels do not go down.

**Fix:** Give each level a smaller number than the one before; the last may be 0.

### JS_INSTANCED_LOD_SHADOW

`shadowLevel` names a level that is not there.

**Fix:** Levels count from 0.

### JS_INSTANCED_LOD_COUNT

The number of copies is not a whole number above 0.

**Fix:** Pass the greatest number you will need.

### JS_INSTANCED_LOD_INDEX

A copy outside the number of copies was named.

**Fix:** Use 0 to count - 1.

### JS_INSTANCED_LOD_COLORS

A colour was set and there are no colours.

**Fix:** Make it with `{colors: true}`.

### JS_INSTANCED_LOD_ATTRIBUTE

An attribute got the wrong number of values for one copy.

**Fix:** Give the number in the message.

### JS_STILL_MATRIX_WRITTEN

An object's matrix was written by hand and would be overwritten.

**Fix:** Set `matrixAutoUpdate = false` on it.

### JS_OCCLUSION_SCENE

Occlusion did not get the scene.

**Fix:** Pass the `THREE.Scene` that is rendered.

### JS_OCCLUSION_TWICE

The scene has an Occlusion already.

**Fix:** Keep one for each scene.

### JS_OCCLUSION_OBJECT

Something that is no mesh was given.

**Fix:** Pass a Mesh, an InstancedMesh or an object with `{geometry}`.

### JS_OCCLUSION_SEE_THROUGH

A see-through material cannot hide what is behind it.

**Fix:** Give `{geometry}` of the part that does.

### JS_WORLD_SCENE

World did not get the scene.

**Fix:** Pass the scene, or a Group in it.

### JS_WORLD_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Use a name and a value as the message says.

### JS_WORLD_LOADER

`open` did not get a loader.

**Fix:** `world.open(folder, new GLTFLoader())`.

### JS_WORLD_OPEN

`world.json` is missing or is not from `engine split`.

**Fix:** Make the folder with `engine split town.glb src\town` and check the path.

### JS_WORLD_BUILD

Your `build` or `far` function threw an error for a square.

**Fix:** Fix the error in the message; the square is tried again.

### JS_WORLD_SLOW_BUILD

Making a square held up the picture.

**Fix:** Put `await` between its parts, or use a Worker.

### JS_SPLIT_NODE

Node.js 22 or later is not found.

**Fix:** Install it, or pass `-Node <node.exe>`.

### JS_SPLIT_FILE

The file is missing or is not glTF 2.

**Fix:** Export it as glTF 2 (`.glb`).

### JS_SPLIT_FOLDER

The folder holds something else.

**Fix:** Name a new folder.

### JS_SPLIT_SIZE

The size of a square is not above 0.

**Fix:** Pass metres, for example `-Size 64`.

### JS_SPLIT_FAR

`-Far` is below 0.

**Fix:** Pass 0 or more.

### JS_SPLIT_OPTION

An option is unknown.

**Fix:** Use those in the message.

### JS_SPLIT_DRACO

The compressed meshes in the file cannot be read.

**Fix:** Export the file again, or without Draco.

### JS_SPLIT_THREE

The file is compressed and three.js is not found.

**Fix:** Pass `--three <node_modules/three>`.

## Ways, enemies and squads

### JS_NAV_SETTING

A NavMesh or Crowd setting is unknown.

**Fix:** Use a name from the message.

### JS_NAV_AGENT

An agent's setting is unknown.

**Fix:** Use a name from the message.

### JS_NAV_CELL

The cells are too large to tell slopes from steps.

**Fix:** Make `cell` no larger than the message says.

### JS_NAV_SIZE

An object covers too many cells.

**Fix:** Use a larger `cell`, or leave far ground out.

### JS_NAV_OBJECT

A SkinnedMesh or BatchedMesh cannot be ground or wall.

**Fix:** Set `userData.navigation = false`, or give a simple Mesh.

### JS_NAV_TARGET

`follow` needs an object with a position.

**Fix:** Pass an Object3D.

### JS_BRAIN_CROWD

Brains needs a Crowd.

**Fix:** `new Brains(level, new Crowd(nav))`.

### JS_BRAIN_LEVEL

The level is not an Object3D.

**Fix:** Pass the Group that holds walls and floor.

### JS_BRAIN_AGENT

`add` needs an agent of the crowd.

**Fix:** `brains.add(crowd.add(position), {...})`.

### JS_BRAIN_SETTING

A setting is unknown.

**Fix:** Use a name from the message.

### JS_BRAIN_STATE

There is no such state.

**Fix:** Use a name from the message, or add it to `states`.

### JS_BRAIN_TARGET

`follow` needs an object with a position.

**Fix:** Pass an Object3D.

### JS_BRAIN_SQUAD

`squad` needs what `brains.add` returned.

**Fix:** `brains.squad([a, b])`.

### JS_BRAIN_SAVE

The saved brains do not fit the present ones.

**Fix:** Add the same brains in the same order before loading.

## A game made of parts (`js-three-parts`)

### PARTS_TABLE

`src/parts.json`, the folders in `src/parts` and the imports in `src/index.js` do not agree, or the parts use each other in a circle.

**Fix:** Follow the message. A circle is cut with an event: the part that is used tells, the other listens.

### PARTS_FILE

A file that every part has is missing or has a syntax error.

**Fix:** Each part has `index.js`, `fake.js`, `test.js` and `contracts/<part>.d.ts`.

### PARTS_IMPORT

A part reads a file of another part, or one that is not for parts.

**Fix:** Take what the other offers from `uses`. Free are the own folder, `src/look.js`, `src/assets`, `js/engine` and packages.

### PARTS_USES

A part uses another one it did not declare, or something that is not offered.

**Fix:** Ask the designer to add it to `uses` in `src/parts.json`, or to the contract.

### PARTS_CONTRACT

What `create()` returns, or what others take from it, is not what `contracts/<part>.d.ts` says.

**Fix:** Give what is promised and keep the rest inside. If the contract lacks something, ask the designer.

### PARTS_EVENT

An event is told or heard that nobody declared.

**Fix:** Its teller names it in `tells` in `src/parts.json`; check the spelling.

### PARTS_GLOBAL

A part writes to `window` or `globalThis`, where others meet it by chance.

**Fix:** Offer it in the contract, or tell an event.

### PARTS_RANDOM

A part uses `Math.random`, so a recorded game cannot be repeated.

**Fix:** Use the `random()` that `create()` gets.

### PARTS_TIME

A part reads the real time (`performance.now`, `Date.now`, `THREE.Clock`), so checks and replays differ from run to run.

**Fix:** Add up the `seconds` that `update(seconds)` gets.

### PARTS_OUTSIDE

A file was changed that is not in the part.

**Fix:** Undo it, and ask its owner or the designer.

### PARTS_GIT

git could not compare with the branch given in `-Base`.

**Fix:** Check the name; fetch it first if it is on another machine.

### PARTS_BASE

`-Base` was given without a part.

**Fix:** `engine parts enemies -Base main`.

### PARTS_NODE

Node.js 22 or later is not found.

**Fix:** Install it, or pass `-Node <node.exe>`.

### PARTS_CREATE

A file of a part lacks its function, or `create()` returns no object.

**Fix:** `export function create({...}) { return {...}; }`; a test is `export default ({part, check}) => ...`.

### PARTS_CHECK

The test of a part found something wrong, or cannot run as it is.

**Fix:** Read which check it was. A test longer than 1.9 s says `export const seconds = ...` and needs more `--frames`.

## Effects (`engine effect`, `engine bake`)

### EFFECT_FILE

The file is not under the game's `src`.

**Fix:** Name a file in `src`.

### EFFECT_EXPORT

The module has no export of that name.

**Fix:** Use one from the message, or add `export default`.

### EFFECT_KIND

The export is not an effect.

**Fix:** Give options of Particles, an Object3D, `{object, update}`, a list, or a function that gives these.

### EFFECT_EMPTY

The effect gives nothing to draw.

**Fix:** Return at least one object.

### EFFECT_LOAD

A file of the effect did not load within 20 seconds.

**Fix:** Check the paths in the message.

### EFFECT_TIMES

The moments are not in order, or are later than 120 seconds.

**Fix:** Pass them as `0.25,1,2`.

### EFFECT_BOX

The part to look at is not four numbers.

**Fix:** `left,bottom,right,top` in metres.

### EFFECT_UNSEEN

Nothing is seen at these moments within 12 m of the middle.

**Fix:** Choose other moments, or build the effect around the origin.

### EFFECT_FAILED

The effect did not run.

**Fix:** Fix the error above.

### EFFECT_BAKE

The file to write does not end in `.json`.

**Fix:** For example `src\fire.json`.

### EFFECT_BAKE_NODE

Node.js 22 or later is not found.

**Fix:** Install it, or pass `-Node <node.exe>`.

## Parts of a scene: cloth, ropes, ragdolls, breaking things

### CLOTH_MESH

Cloth did not get a plain Mesh, or the mesh is cloth already or has morph targets.

**Fix:** Give the mesh inside the model: `model.getObjectByName('cape')`.

### CLOTH_AGAINST

What the cloth lies on cannot be used.

**Fix:** Pass an Object3D or a list of them; no BatchedMesh.

### CLOTH_BODY

No shape was found for a character, so the cloth goes through it.

**Fix:** See the reason in the message; use a model with a usual skeleton, or give plain meshes in `against`.

### CLOTH_PIN

`pin` names no place of this mesh.

**Fix:** `'top'`, `'bottom'`, `'left'`, `'right'`, `'corners'`, a list of vertices, or a function of the place.

### CLOTH_SIDE

The cloth is seen from one side only.

**Fix:** `material.side = THREE.DoubleSide`.

### CLOTH_SIZE

The mesh has too many points, or too few triangles to bend.

**Fix:** Some thousand points are plenty: `new PlaneGeometry(width, height, 24, 16)`.

### CLOTH_SETTING

A setting is unknown.

**Fix:** Use a name from the message.

### CLOTH_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says; `update()` takes the seconds since the last frame.

### CLOTH_VECTOR

A place or direction is of the wrong form.

**Fix:** `[x, y, z]` or a Vector3.

### ROPE_END

The rope's ends or its length do not fit together.

**Fix:** Give `from`, and `to` or `length`; `carry` only for a rope with a free end.

### SWAY_MODEL

Sway did not get a model with bones.

**Fix:** Pass `gltf.scene`.

### SWAY_BONES

No bone was found to sway.

**Fix:** Name them from the message's list: `bones: ['...']`.

### RAGDOLL_MODEL

The model has no SkinnedMesh, or is mirrored.

**Fix:** Pass `gltf.scene`, without a negative scale.

### RAGDOLL_LEVEL

There is nothing to fall on, or it cannot be used.

**Fix:** Give `level` (meshes) or `ground` (a height or a function).

### RAGDOLL_JOINT

`joints` names a bone that is no joint.

**Fix:** Use a name from the message.

### RAGDOLL_SETTING

A setting is unknown or lacks another one.

**Fix:** Follow the message.

### RAGDOLL_NUMBER

A setting is not a number, or too small.

**Fix:** Pass a number as the message says.

### RAGDOLL_VECTOR

A place or direction is of the wrong form.

**Fix:** `[x, y, z]` or a Vector3.

### FRACTURE_MESH

The object has no plain Mesh, or its points are not numbers.

**Fix:** Give a Mesh or a group of them; look for NaN in the geometry.

### FRACTURE_KIND

`like` names an unknown material.

**Fix:** Use one from the message.

### FRACTURE_LEVEL

The pieces have nothing to fall on.

**Fix:** Give `level` (meshes) or `ground` (a height or a function).

### FRACTURE_SETTING

A setting is unknown or lacks another one.

**Fix:** Follow the message.

### FRACTURE_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### FRACTURE_VECTOR

A place or direction is of the wrong form.

**Fix:** `[x, y, z]` or a Vector3.

## Particles, films, impacts, trails, distortion and sea

### PARTICLES_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Use a name or a value from the message.

### PARTICLES_FROM

`from` has the wrong form.

**Fix:** `'point'`, `{sphere: r}`, `{ball: r}`, `{disc: r}`, `{ring: r}`, `{box: [x, y, z]}`, `{mesh}` or a function.

### PARTICLES_CURVE

A list over the life of a particle is empty, or its times do not go up.

**Fix:** Give at least one value and rising times.

### PARTICLES_GRAVITY

`gravity` as a number pulls down when it is above 0.

**Fix:** Use `9.8`; for what floats up use `rise`.

### PARTICLES_MOST

More particles were asked for at once than `max`; the rest is left out.

**Fix:** Raise `max`, or make fewer or shorter-lived ones.

### PARTICLES_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### PARTICLES_VECTOR

A place or direction is of the wrong form.

**Fix:** `[x, y, z]` or a Vector3.

### FILM_FILE

The film is missing, or was not made by `engine bake`.

**Fix:** Check the path, and pass what `await loadFilm(url)` gives.

### FILM_SETTING

A setting is unknown or does not suit this film.

**Fix:** Follow the message.

### FILM_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### IMPACT_HIT

The place of the hit is of the wrong form.

**Fix:** Pass one hit, `raycaster.intersectObject(level)[0]`, or `{point, normal}`.

### IMPACT_KIND

There is no such kind of impact.

**Fix:** Use one from the message.

### IMPACT_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message.

### IMPACT_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says; `update()` takes the seconds since the last frame.

### IMPACT_VECTOR

A place or direction is of the wrong form, or has no length.

**Fix:** `[x, y, z]` or a Vector3.

### SHAKE_CAMERA

Shake did not get a camera it can move.

**Fix:** `new Shake(camera)`, with `matrixAutoUpdate` left on.

### TRAIL_TARGET

Trail did not get the object that moves.

**Fix:** `new Trail(object3D, {...})`.

### DISTORT_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message.

### DISTORT_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### OCEAN_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message; `direction` is `[x, z]`.

### OCEAN_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### OCEAN_GROUND

`ground` has no mesh or is of the wrong form.

**Fix:** A Mesh, a Group, a list of them, a number or `(x, z) => height`.

### OCEAN_FLOAT

The thing cannot float, or floats already.

**Fix:** Pass an Object3D, or a cannon-es Body after `addShape()`, once.

### TERRAIN_SETTING

A setting is unknown.

**Fix:** Use one of the names in the message.

### TERRAIN_NUMBER

A setting is not a number, or out of its range; or there are too many points, squares, or objects that tread.

**Fix:** Follow the message; a larger `spacing` makes fewer points.

### TERRAIN_HEIGHT

`height`, or the function given to `shape()`, does not give a height.

**Fix:** Give `(x, z) => metres`, a number, or `{data, width}` with `width * width` finite numbers.

### TERRAIN_LAYER

`layers` cannot be used, or there is no layer of that name.

**Fix:** 1 to 8 layers, the first without rules; at most 4 with `where` or `painted`, at most 8 pictures.

### TERRAIN_CAMERA

`update()` got no camera.

**Fix:** `land.update(camera, seconds)` with the camera that is rendered with.

### TERRAIN_OBJECT

`land.lay()` or `land.reveal()` got something that is no Object3D, or a thing to lay down that has no mesh yet.

**Fix:** `land.lay(mesh)` after the model has loaded; `land.reveal(hero.object)` with what stands in the scene, `land.reveal(null)` to end it.

### TERRAIN_BODY

`body()` got no cannon-es.

**Fix:** `import * as CANNON from 'cannon-es'` and `land.body(CANNON)`.

### PLANT_OBJECT

What was given to `plant()` cannot be copied: no mesh in it, or a skinned one.

**Fix:** Give an Object3D with plain meshes, or a list of them.

### PLANT_KIND

There is no such tree.

**Fix:** Use a `kind` of the message, or a model of yours.

### PLANT_COUNT

There would be more copies than `max`.

**Fix:** A larger `spacing`, narrower rules, or a larger `max`.

### BOUNCE_SETTING

A setting of `Bounce` is unknown, or its number is out of range.

**Fix:** Use a name and a number of the message.

### BOUNCE_RENDERER

`new Bounce(renderer, scene)` was given something else than a `WebGLRenderer` first.

**Fix:** Pass the `WebGLRenderer` that draws the scene.

### BOUNCE_SCENE

`new Bounce(renderer, scene)` was given something else than a `Scene` second.

**Fix:** Pass the `Scene`, not a group in it.

### BOUNCE_CAMERA

`bounce.update(camera)` was called without a camera.

**Fix:** Pass the camera of the picture: in a large scene the points go with it.

### BOUNCE_DISPOSED

`update()` of a `Bounce` that is no longer in use: after `dispose()`, or because another `Bounce` has been made. There is one at a time.

**Fix:** Keep the newest one. For a new level make a new `Bounce` and forget the old one.

### JS_BOUNCE_ARGUMENTS

The C# half of `js/engine/bounce.js` was asked for more things, lamps, pictures or points than it takes: 1,048,576 copies of things, 1,024 lamps, 4,096 pictures, 32,768 points.

**Fix:** Leave small things out with `userData.bounce = false`.

### LIGHT_TWICE

A `ShaderMaterial` has `#include <engine_light>` and one of three.js's own light chunks (`lights_pars_begin`, `shadowmap_pars_fragment`, `lights_..._pars_fragment`). Both declare the same uniforms.

**Fix:** Take three.js's chunk out; `engineLight(place, facing)` has all of its lights and shadows.

### LIGHT_IN_VERTEX_SHADER

`#include <engine_light>` is in a `vertexShader`. The light is worked out for each pixel.

**Fix:** Move it into the `fragmentShader`; hand the place and the normal in the world over as varyings.

### LIGHT_RAW_SHADER

`#include <engine_light>` is in a `RawShaderMaterial`, which gets no `viewMatrix` and no light settings from three.js.

**Fix:** Use a `ShaderMaterial` and take out the lines it adds itself (`precision`, `position`, `projectionMatrix`, ...).

### LIGHT_THREE_VERSION

`#include <engine_light>` is built from the shaders of three.js r174, and the page uses another version.

**Fix:** Use the three.js of the engine.

### LENS_RENDERER

Lens cannot recover distance from this renderer or camera.

**Fix:** Use a WebGLRenderer without reversed or logarithmic depth and a PerspectiveCamera with 0 < near < far.

### LENS_SETTING

Lens received an unknown option, an invalid number or another renderer's light.

**Fix:** Check fStop, focalLength and sensorWidth against the range in the message. Pass elapsed seconds, samples of 0, 2 or 4 and a VolumetricLight on the same renderer.

### LENS_FOCUS

The target, or the value returned by the focus function, has no usable distance.

**Fix:** Pass positive metres, a finite world point (Vector3 or three numbers in an array), or an Object3D such as gltf.scene.

### LENS_DEPTH

Lens needs scene depth and cannot read and write the same target.

**Fix:** Attach a DepthTexture before drawing the scene. Set a different output target or null before over(). Alternatively use lens.render(scene, camera).

### WEAR_OBJECT

The object has no usable triangles, is batched or already has wear.

**Fix:** Pass an ordinary mesh, SkinnedMesh, InstancedMesh or group of meshes. Dispose of a previous wear treatment before applying another one.

### WEAR_MATERIAL

A mesh under the selected object uses a material that cannot take wear.

**Fix:** Select just the meshes with MeshStandardMaterial or MeshPhysicalMaterial. Check every entry of a material array.

### WEAR_SETTING

The kind, amounts, scale, seed or option name do not match the wear settings.

**Fix:** Use a kind listed in the message, edges, dirt and scratches from 0 to 1, positive scale and an integer seed.

### WEAR_SHADER

Another shader modification has removed an insertion point used by wear.

**Fix:** Keep the begin_vertex and normal_fragment_maps includes in onBeforeCompile, or apply wear before modifying their contents.

### VOLUMETRIC_SETTING

A setting of `VolumetricLight` is unknown, or `wind` is not `[x, y, z]`.

**Fix:** Use a name of the message.

### VOLUMETRIC_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### VOLUMETRIC_RENDERER

`VolumetricLight` was given something else than a `WebGLRenderer`, or one with a logarithmic or reversed depth buffer.

**Fix:** `new THREE.WebGLRenderer({antialias: true})`. For `WebGPURenderer` use three.js's `VolumeNodeMaterial`.

### VOLUMETRIC_DEPTH

`over()` needs a render target with a `depthTexture`, and cannot write into the target it reads.

**Fix:** `target.depthTexture = new THREE.DepthTexture(width, height)`, then `renderer.setRenderTarget(null)` or another target before `over()`.

### SKY_SETTING

A setting is unknown.

**Fix:** Use one of the names in the message.

### SKY_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### SKY_WEATHER

There is no weather of that name.

**Fix:** Use a name of the message, or numbers such as `{rain: .3}`.

### SKY_THREE

`new Sky({volumetric: true})` puts its clouds into the shaders of three.js r174, and the page has loaded another three.js.

**Fix:** Import `three` as the import map of the template has it, or leave `volumetric` out.

### SKY_CAMERA

The camera, or the renderer for `environment()`, is missing.

**Fix:** `sky.update(camera, seconds)`; `sky.environment(renderer)`.

### SKY_OBJECT

`soak()` or `setShelter()` got something else than Object3Ds, or more than 16 shelters.

**Fix:** Give Object3Ds; put small roofs into one Group.

### RIVER_SETTING

A setting is unknown.

**Fix:** Use one of the names in the message.

### RIVER_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### RIVER_LAND

The first argument is not a Terrain.

**Fix:** `new River(land, options)` with a `Terrain` of `terrain.js`.

### RIVER_PATH

There is no way for the water, or both `from` and `path` were given.

**Fix:** Give one of them; a spring lies on the land, above the sea.

### RIVER_UPHILL

The water would have to run uphill, deep under the ground.

**Fix:** Order the points from the top down, lead the river round the hill, or raise `cut`.

### RIVER_FLOAT

`float()` got no Object3D.

**Fix:** `river.float(object)`.

## Somebody who walks

### CHARACTER_MODEL

The first argument is not a model.

**Fix:** Pass the loaded model: `new Character(gltf.scene, {level})`.

### CHARACTER_LEVEL

There is nothing to stand on, `level` is not made of three.js objects, or a `BatchedMesh` is in it.

**Fix:** Pass the group or the scene with the floor as `level`, or a list of them. For a `BatchedMesh` that is only to be seen: `userData.solid = false`.

### CHARACTER_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Use one of the names in the message; `physics` is the `CANNON.World`, not a body; `water` is a height or `(x, z) => height` (an `Ocean` is found without it).

### CHARACTER_INPUT

`update(seconds, {x, z})` did not get numbers.

**Fix:** Pass the time since the last frame in seconds, and look for `NaN` in the direction, e.g. from normalizing a vector of length 0 by hand.

## Animation of models

### FOLLOW_CAMERA

The first argument is not a `PerspectiveCamera`.

**Fix:** `new FollowCamera(camera, hero, {element: renderer.domElement})`.

### FOLLOW_TARGET

There is nobody to follow or to lock on.

**Fix:** Pass a `Character` or an `Object3D`; `lock(null)` ends the lock.

### FOLLOW_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message. The canvas is given by name: `{element: renderer.domElement}`.

### FOLLOW_LEVEL

`level` is not something that can be in the way, or it was given with a `Character`.

**Fix:** Leave it out with a `Character`, which has its level; else pass a group, a mesh, the scene, or a list of them.

### FOLLOW_INPUT

A number is missing or is `NaN`.

**Fix:** `way(right, ahead)` and `turn(right, down)` need two numbers, `update(seconds)` the time since the last frame.

### ANIMAL_LEVEL

`level` is not something to walk on.

**Fix:** `new Animal(model, {level})` with a group, a mesh, the scene, or a list of them.

### ANIMAL_MODEL

There is no model, or not four legs, no common bone, or a name that is not in the model.

**Fix:** The message lists the bones. `new Animal(gltf.scene, {feet: ['Paw_FL', 'Paw_FR', 'Paw_BL', 'Paw_BR'], head: 'Head', tail: 'Tail_01'})`; the ends of the legs in any order. Two legs: `Body`; six or eight: `Legs`.

### ANIMAL_SETTING

An option of Animal does not exist or is out of its range.

**Fix:** The message lists the options and what they take. `rest('sit')`, `rest('lie')`, `rest(null)`.

### ANIMAL_TARGET

`look()` or `eat()` got something that is no place.

**Fix:** `look(object)`, `look(vector)`, `look(() => vector)`, `look(null)`; `eat(true)` for the ground, `eat(trough)`, `eat(false)`.

### BODY_LEVEL

`level` is not something to walk on.

**Fix:** `new Body(model, {level})` with a group, a mesh, the scene, or a list of them.

### BODY_MODEL

There is no model.

**Fix:** `new Body(hero)` with a Character, or `new Body(gltf.scene, {level})`.

### BODY_POSE

A part of the body or one of its movements has another name, or a value is not a number.

**Fix:** The message lists what there is: `body.pose.chest.turn = .4`, `body.act([[.2, {rightUpperArm: {forward: 1.5}}], [.3]])`.

### BODY_SETTING

An option of Body does not exist or is out of its range.

**Fix:** The message lists the options and what they take.

### BODY_TARGET

`look()` or `hit()` got something that is no place or no direction.

**Fix:** `look(object)`, `look(vector)`, `look(() => vector)`, `look(null)`; `hit(direction, strength)` with a Vector3 that is not zero.

### HUMAN_BONES

A part of the body was not found in the skeleton, or `bones` names something that is not there.

**Fix:** The message lists the bones of the model: `retarget(a, b, {bones: {to: {head: 'Skull'}}})`, `from` for the model the clips come from. Animals are not human bodies.

### HUMAN_CLIP

The file has no clips, or a clip moves nothing in the model it came with.

**Fix:** Pass the file the clips are in, with its own model.

### HUMAN_FILE

Clips alone were given; how their model stands at rest is not known from them.

**Fix:** Pass what the loader gave: `retarget(soldier, hero.scene)`, not `soldier.animations`.

### HUMAN_MODEL

A model is missing.

**Fix:** `retarget(file, gltf.scene)`, `new Human(gltf.scene)`.

### LEGS_LEVEL

`level` is not something to walk on.

**Fix:** `new Legs(model, {level})` with a group, a mesh, the scene, or a list of them.

### LEGS_MODEL

No legs were found: a leg is a chain of joints that ends on the floor while the model stands.

**Fix:** Name the ends: `new Legs(model, {feet: ['Paw_FL', 'Paw_FR', ...]})`; the message lists the bones.

### LEGS_SETTING

An option of Legs does not exist or is out of its range.

**Fix:** The message lists the options.

### LIMBS_MODEL

No bones, no arms and legs that can be told apart, or a bone that does not exist.

**Fix:** Pass the `Character` or the loaded model (`gltf.scene`); for an unusual skeleton name the ends: `bones: {leftHand: 'Hand_L', leftFoot: 'Foot_L'}`. The message lists the bones.

### LIMBS_LEVEL

`level` is not something to stand on.

**Fix:** Pass a group, a mesh, the scene, or a list of them. With a `Character` leave it out.

### LIMBS_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message; times are in seconds, and `turn: true` needs an `Object3D`.

### LIMBS_NAME

There is no such limb, or it was not found in this skeleton.

**Fix:** Use `'leftHand'`, `'rightHand'`, `'leftFoot'` or `'rightFoot'`; where the message says that it was not found, give its bone in `bones`.

### LIMBS_TARGET

`hold()` did not get a place.

**Fix:** Pass an `Object3D`, a `Vector3` of the world, or a function that returns one of them each frame; to end it call `letGo()`.

### ANIMATOR_TARGET

The first argument is not a model.

**Fix:** Pass the loaded model: `new Animator(gltf.scene, gltf.animations)`.

### ANIMATOR_CLIP

The model has no clips, or none with this name.

**Fix:** Use one of the names in the message, or pass the `AnimationClip` itself.

### ANIMATOR_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message; times are in seconds.

### ANIMATOR_STATE

A state or a blend is not of the form that is needed.

**Fix:** Give each state either `clip` or `blend: {clip: value}`, and leave one without `when` (or give `move`).

### ANIMATOR_VALUE

`update()` did not get a number that the state goes by.

**Fix:** Pass it each frame, e.g. `anim.update(seconds, {speed: velocity.length()})`; look for `NaN` before.

### ANIMATOR_PART

The part is not to be found in this skeleton, or the clip does not move it.

**Fix:** Give the bone it begins at, e.g. `{part: 'Spine'}`; the message lists the bones.

### ANIMATOR_FOREIGN

A clip moves none of the bones of this model: it was made for another one.

**Fix:** Give the whole file among the clips: `new Animator(hero.scene, [...hero.animations, soldier], ...)`, not `...soldier.animations`.

### ANIMATOR_MOTION

`motion: true` was asked of a clip that stays on the spot.

**Fix:** Leave `motion` out and move the character by the game's code.

### ANIMATOR_TRAVELS

A note, not an error: the clip carries the model away, and it would jump back at the end.

**Fix:** Play it with `{motion: true}` and add `anim.motion` to the character's position each frame.

## Cutscenes

### CUTSCENE_CAMERA

The camera is missing, or is changed like another object.

**Fix:** `new Cutscene(camera)`; move it with shots.

### CUTSCENE_TARGET

The first argument is not what the call changes.

**Fix:** Pass the object itself; `along()` and `act()` need an Object3D.

### CUTSCENE_VALUE

The target has no such value, or it cannot go to what was given.

**Fix:** Give the same kind of value; use `set()` for what does not change bit by bit, and `call()` for functions.

### CUTSCENE_PLACE

A place is of the wrong form.

**Fix:** `[x, y, z]`, a Vector3, an Object3D or a function that gives one; a path needs two or more.

### CUTSCENE_TIME

The time is of the wrong form.

**Fix:** A number of seconds, `'<'`, `'+=1'` or a label.

### CUTSCENE_LABEL

There is no such label yet, or the name cannot be one.

**Fix:** Add the label before it is used.

### CUTSCENE_EASE

There is no such ease.

**Fix:** Use one from the message.

### CUTSCENE_CLIP

`act()` did not find the animation.

**Fix:** Pass an AnimationClip or the name of one in the model.

### CUTSCENE_SOUND

A sound is of the wrong kind, or not loaded yet.

**Fix:** Load it before the scene, or give a `duration`.

### CUTSCENE_TEXT

`say()` got no text.

**Fix:** Pass a text.

### CUTSCENE_CALL

`call()` got no function.

**Fix:** `call(() => door.open())`.

### CUTSCENE_SETTING

A setting is unknown or lacks another one.

**Fix:** Follow the message.

### CUTSCENE_NUMBER

A setting is not a number, or out of its range.

**Fix:** Pass a number as the message says.

### CUTSCENE_PLAYING

The scene was changed while it plays.

**Fix:** Build it before `play()`; `skip()` ends it.

### CUTSCENE_UPDATE

The scene plays, but nothing moves it.

**Fix:** Call `update(seconds)` in each frame.

## Languages

### LANGUAGE_TEXTS

The texts are not in the expected form.

**Fix:** `{en: {start: 'Start'}, ja: {start: '...'}}`.

### LANGUAGE_CODE

A language's code is wrong.

**Fix:** Use codes such as `en`, `ja`, `pt-BR`, `zh-Hans`.

### LANGUAGE_MISSING

A text is missing in this language; another language's is shown.

**Fix:** Add the text for that key.

### LANGUAGE_NUMBER

The text has forms for numbers and got no number.

**Fix:** `t('key', {n: 3})`.

### LANGUAGE_VALUE

The text has a `{place}` and got no value for it.

**Fix:** Pass it: `t('key', {name: ...})`.

### LANGUAGE_FIT

A text does not fit its element in this language.

**Fix:** Shorten it, or let the element grow or wrap.

### LANGUAGE_NONE

The game did not start, or its page makes no Language.

**Fix:** Fix the page, or import `../js/engine/language.js`.

### LANGUAGE_FAILED

The game did not run to its end in one language.

**Fix:** Fix the errors printed above it.

### LANGUAGE_UNKNOWN

The game does not have the language asked for.

**Fix:** Use one from the message.

## Rooms (playing together)

### ROOM_NO_SERVER

The room server did not answer.

**Fix:** Start it (docs/js-backend.md), and check the address and the firewall.

### ROOM_FULL

The room has as many players as the server allows.

**Fix:** Join another room, or raise the server's limit.

### ROOM_REFUSED

The server refused the player.

**Fix:** Read the message; catch the error and tell the player.

### ROOM_NO_NETWORK

This platform has no WebSocket.

**Fix:** The game cannot play together here; offer to play alone.

### ROOM_NAME

The room's name is not a text of 1 to 64 letters.

**Fix:** Pass such a name.

### ROOM_KEY

The thing's name is not a text of 1 to 64 letters.

**Fix:** Pass such a name.

### ROOM_MESSAGE

`undefined` was sent.

**Fix:** Send a value; `null` is allowed.

### ROOM_TOO_LARGE

A message is too long.

**Fix:** Send what changed, not everything.

### ROOM_RATE

`rate` is outside 1 to 60.

**Fix:** Pass how often a second it is sent.

### ROOM_THINGS

One player hosts more than 100 things.

**Fix:** Combine small things into one.

### ROOM_SHARE_OBJECT

What is shared is not an Object3D.

**Fix:** Pass an Object3D or null.

### ROOM_SHARE_DATA

What goes with the shared object is not a function.

**Fix:** Pass a function that gives the values.

### ROOM_SHARE_NAN

The shared object's place is NaN; nothing is sent.

**Fix:** Find the calculation that gives NaN (often a division by 0).

### ROOM_NO_ONASK

A player asked the referee and `room.onAsk` is not set.

**Fix:** Set it for every player; anyone can become the referee.

### ROOM_NOT_UPDATED

Messages wait and nobody reads them; the older half is gone.

**Fix:** Call `room.update()` in each frame.

### ROOM_SERVER_OLD

The room server is from an older SDK.

**Fix:** Take `rooms.mjs` of this SDK.

## Shaders before the first picture (`prepare`)

### PREPARE_RENDERER

The first argument is not a renderer of three.js.

**Fix:** `prepare(renderer, scene, camera)`.

### PREPARE_SCENE

The second argument is not a `Scene`.

**Fix:** Pass the scene that is drawn, not a group in it: lights and fog are part of a shader.

### PREPARE_CAMERA

The third argument is not a camera.

**Fix:** Pass the camera the scene is drawn with.

### PREPARE_SETTING

A setting is unknown or its value cannot be used.

**Fix:** Follow the message. `target` is a render target or a TSL pass node, `also` a list of `[object, material]`.

### PREPARE_FAILED

A shader was refused, or it was not ready ten seconds after the last one. The game goes on, and the thing named is not drawn or is wrong.

**Fix:** Mend the material of the thing named; the graphics system's own message stands before it on the console.

## Saved games (`Save`)

### SAVE_NAME

The save has no name.

**Fix:** `new Save('my-game')`.

### SAVE_VERSION

The version is not a whole number from 1.

**Fix:** Pass such a number.

### SAVE_KEEP

`keep` got no name, or one that is kept already.

**Fix:** Give each kept thing its own name.

### SAVE_SLOT

The slot is not a text.

**Fix:** Pass a text, for example `'1'`.

### SAVE_FULL

There is no more room to save.

**Fix:** Save less, or delete old slots.

### SAVE_CLOSED

The storage does not take the save.

**Fix:** Look at the reason in the message; a browser's private window may refuse it.

### SAVE_DAMAGED

The save cannot be read.

**Fix:** Offer another slot; `problem` holds the code.

### SAVE_NEWER

The save was made by a newer version of the game.

**Fix:** Update the game.

### SAVE_UPGRADE

The save is of an older version and could not be brought up to date.

**Fix:** Add `upgrade[version]`, or fix the error in it.

### SAVE_READ

What was read does not fit the game; the game is as before.

**Fix:** Fix the error in the message.

### SAVE_NEW

A thing appeared inside a kept one after `keep()`, so reading could not make it again.

**Fix:** Keep it under a name of its own, or keep the group with `{make: data => ..., drop: thing => ...}`.

### SAVE_MAKE

Your `make` function gave a promise or no object.

**Fix:** Load what it needs before `read()`, and return the object.

### SAVE_MADE

What your `make` function gave lacks a part that the saved thing had, or has another kind of thing there.

**Fix:** Let `make` give the thing with that part.

### SAVE_FUNCTION

A function cannot be saved.

**Fix:** Keep the value it depends on instead.

### SAVE_PRIVATE

The class has `#fields`, which only it can see.

**Fix:** Give it `toJSON()` and a static `fromJSON(data)`.

### SAVE_CLASS

The thing lives in WebAssembly.

**Fix:** Keep its values with a function that gives them and one that sets them.

### SAVE_LARGE

What is kept goes too deep, or holds too many things.

**Fix:** Keep the state of the game, not the whole scene.

### SAVE_GONE

A part that was saved is not in the game now, is of another kind, or a kept thing points to one that is not in the save.

**Fix:** Build the game as it was before `read()`, and keep the thing pointed to as well.

### SAVE_PARENT

A kept object is in another group than at `keep()`, and that one is not kept.

**Fix:** Keep the group, or put the object back before saving.

## Many objects in C# (`js-ecs`)

### ECS_BRIDGE

`ECS_BRIDGE_<name>`: the page and the C# simulation do not agree, for example in a name, a number of things or a field.

**Fix:** Follow the message, and compare the page's call with the C# declaration ([ecs-fast.md](ecs-fast.md)).

## iPhone

### JS_WORKER_UNSUPPORTED

iPhone apps have no Worker.

**Fix:** Do the work on the page in small parts, or in C#.

### JS_BUNDLE_WORKER

The page makes a Worker, which iPhone apps do not have.

**Fix:** As above; check `typeof Worker` first.

### JS_BUNDLE_WEBASSEMBLY

The page uses WebAssembly, which iPhone apps do not have.

**Fix:** Use a JavaScript version of the library.

### JS_BUNDLE_MISSING

The app has no bundled page.

**Fix:** Make the bundle before building the app.

### JS_BUNDLE_ARGUMENTS

The bundler lacks `--root` or `--out`.

**Fix:** Pass both.

### JS_BUNDLE_BUILTIN

A module imports a `node:` module.

**Fix:** Use what browsers have.

### JS_BUNDLE_RESOLVE

An import cannot be found.

**Fix:** Correct the path in the message.

### JS_BUNDLE_EXPORT_MISSING

A module imports a name the other one does not export.

**Fix:** Correct the name.

### JS_BUNDLE_SYNTAX

A file has a syntax error.

**Fix:** Fix the line in the message.

### JS_BUNDLE_CONST_WRITE

A script writes to a `const` or an import. A browser throws a TypeError there.

**Fix:** Use `let`, or do not write to it.

### JS_BUNDLE_PARSER

This Node.js does not have the parser the bundler uses.

**Fix:** Use a current Node.js.

### JS_IMPORT_NOT_BUNDLED

`import()` named a module that is not in the bundle.

**Fix:** Import it with a literal path, or name it with `--module`.

### JS_EVALUATE_FAILED

The page's script threw an error.

**Fix:** Fix the error in the message.

### JS_JSC_PLATFORM

JavaScriptCore is part of macOS and iOS only.

**Fix:** Use the usual host on Windows.

### JS_SCREEN_PAUSE_SLOW

The GPU needed long to finish when the app was paused.

**Fix:** Give each frame less GPU work.

### JS_SCREEN_SCALE

The layer's scale changed while the game runs.

**Fix:** Set it before the game starts.

## In the engine

### CANVAS_UPSCALE_SHADER_MISSING

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_AUDIO_HOLD

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_CLOTH_ARGUMENTS

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_FRACTURE_ARGUMENTS

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_POSE_ARGUMENTS

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_RAGDOLL_ARGUMENTS

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_INSTANCED_LOD_ARGUMENTS

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_FONT_SINK_REFERENCES

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_HOST_THREAD

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_IMPORT_HELPER_MISSING

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_BODY_UNKNOWN

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_COMMAND

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_CONVEX_DATA

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_CONVEX_UNKNOWN

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_MESH_DATA

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_PHYSICS_MESH_UNKNOWN

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_RING_END

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_SCOPE_OPEN

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_SCREEN_CLOSE

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_SCREEN_EXTENSION

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_SCREEN_LAST_FRAME

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_TOOL_FAILED

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_TOOL_MISSING

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_TOOL_TIMEOUT

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_UI_ITEM

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_UI_KEPT

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_WEAK_REFERENCE

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### JS_WORKER_SHUTDOWN_FAILED

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### WEBGL2_BACKEND_ATTACH_FAILED

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### WEBGL2_BACKEND_NOT_ATTACHED

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### WEBGL2_PIPELINES_NOT_RECORDED

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### WEBGL2_READBACK_NOT_READY

A check inside the engine or one of its tools did not hold. It is not a mistake in the game's code as such.

**Fix:** Fix other errors printed before it first. If it remains, report it with the whole message and the smallest page that shows it.

### WEBGL2_SPIRV_CACHE_REJECTED

A stored shader did not fit and was translated again.

**Fix:** Nothing is needed.
