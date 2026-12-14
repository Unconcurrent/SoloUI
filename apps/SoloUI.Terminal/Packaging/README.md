# Sologub's Terminal installers

Settings offers three process-exit behaviors. Close on successful exit is the default. A command started with `--hold`
keeps its output regardless of the saved exit behavior. An exited pane that stays open can still be dismissed.

New launches open a separate instance by default. If configured to reuse a window, SoloTerm selects a new tab in an
available instance in the same desktop user session. Use `--new-window` to explicitly open a separate window.

Release media contains both payload lines for one version. `payload/managed/` holds the portable managed application once.
`payload/framework-dependent/<rid>/` and `payload/native-aot/<rid>/` hold the corresponding launchers.
`payload/common/<rid>/` holds matching native transport and platform assets. Each installer assembles its selected line
from those files. The first installation selects the framework-dependent line when the launcher can start with a
compatible .NET 10 or later runtime for its architecture. Otherwise it selects the self-contained NativeAOT line.
Upgrades retain the recorded line. Earlier self-contained CoreCLR installations move to NativeAOT on upgrade.

Managed SoloTerm executables use `LatestMajor` roll-forward to select the highest installed compatible .NET major,
with .NET 10 as the minimum. The Windows GUI, command and COM routes share that policy. Native helpers and
NativeAOT executables do not require a managed runtime configuration.

SoloTerm delivers one current version per delivery target. Retire unused superseded payloads and installer packages
after verifying the new release. Recover from a release defect by publishing a newer verified version.

## Linux

Extract the Linux installer archive and run this from the extracted directory to install for your account.

```sh
./install.sh --user
```

The installer verifies the signed release with Python 3 and OpenSSL. On first install it selects the framework-dependent build if its launcher can start with a compatible .NET 10 or later runtime in a clean environment, and selects NativeAOT otherwise. The command is installed at `~/.local/bin/soloterm` and Sologub's Terminal appears in the desktop application menu. If your shell cannot find `soloterm`, add `~/.local/bin` to your PATH.

To update, extract the newer installer and run the same command. Upgrades retain the recorded runtime line.
A legacy self-contained installation moves to NativeAOT. The installer checks the new launcher and PTY, then makes that
release current for new launches. Existing windows and shells continue from their original release. The installer
retains releases in use and removes them on a later update once they are idle.

For the initial system-wide installation, run `sudo ./install.sh` on a Linux system with PolicyKit, Python 3 and OpenSSL.
For an existing system installation, always use the installed signed updater from an active local login with your ordinary
account. Run it from any terminal, including a SoloTerm window you want to keep open.

```sh
soloterm update soloterm-update.zip
```

Each update must be newer than the active release and match its Linux architecture. A signature or launcher
refusal leaves the current installation in place. Once an update completes, keep the current installer
media and recover from regressions with a newer verified release. Use `--destdir` with an absolute path to stage the
system layout without privileges.

### Prepare a signed Linux update

Put portable managed files under `payload/managed/`, the framework-dependent and NativeAOT launchers named `soloterm` under `payload/framework-dependent/<rid>/` and `payload/native-aot/<rid>/` respectively, and the matching helper named `soloui-pty` under `payload/common/<rid>/`. Keep any flavor-specific files beside their launcher. Use `LatestMajor` roll-forward for the framework-dependent publish. Keep the release private key on the signing machine. Sign paired media with this command.

```sh
python3 apps/SoloUI.Terminal/Packaging/Linux/sign-update.py linux-x64 VERSION payload PRIVATE_KEY.pem soloterm-update.zip
```

For an update to an existing framework-dependent installation, pass `--framework-dependent-only` and stage the managed, framework-dependent and common directories. Prepare both lines at one version for the initial installer archive.

Copy the published `shell-integration/zsh/` directory, including its dotfiles, under `payload/common/<rid>/`. Both launchers load it relative to the running release.

For an extensions-enabled release, keep the published `extensions/` tree in `payload/common/<rid>/`. It contains the guide, generated declarations and runnable example. The framework-dependent
publisher also prepares the modules for unchanged bundled extensions in this tree. Both launcher lines use them. Preserve `licenses/QuickJS-ng.txt` and the two notices in `licenses/TypeScript/` via the ordinary notice carrier. In each framework-dependent line copy the published QuickJS shared library at its original `native/<rid>/` path. NativeAOT links the matching QuickJS archive into the launcher. The macOS installer places the common authoring files under the versioned app's `Contents/Resources/extensions`. An extensions-enabled macOS publish also requires QuickJS native build inputs for that architecture.

The Linux x64 QuickJS binaries use the pinned QuickJS-ng 0.16.2 and the in-tree shim. Build them in Ubuntu 20.04 x64 using `CC=gcc AR=ar STRIP=strip bash vendor/QuickJS.Aot/QuickJS.Aot/native/build.sh linux-x64`. That build keeps QuickJS within the existing glibc 2.34 requirement of the PTY helper. Check the staged shared library with `readelf --version-info` and exercise the packaged CLI on Ubuntu 22.04.

The signing tool checks the native launcher and PTY files for the target architecture before signing. For the initial installer archive, bundle the unmodified `soloterm-update.zip` with the trusted bootstrap files `install.sh`, `sign-update.py`, `soloterm.desktop`, `soloterm.svg`, `soloterm-system-update`, `com.sologub.soloterm.update.policy`, and `release-public.pem`. The SVG and public key come from `Assets/`.

The update ZIP contains `release.txt` with the platform and three-part version on separate LF-terminated lines, regular files under `payload/`, and `SIGNATURE.txt`. Paths are unique, ASCII and case-sensitive. Each path segment uses letters, digits, dot, underscore or hyphen, and cannot be empty, `.` or `..`.

Each signature line is Base64 of an ASN.1 DER ECDSA P-256 signature. The signed stream starts with the ASCII bytes `SoloTerm release 1` followed by a NUL byte. It then contains every entry except `SIGNATURE.txt`, sorted by path in ASCII order. Each entry contributes its unsigned 32-bit big-endian path length, path bytes, unsigned 64-bit big-endian data length and uncompressed data bytes. A signature from the embedded release key authorizes the complete stream regardless of ZIP compression or entry order.

## Windows

Open `SoloTerm-Setup-x64.exe` on Windows x64 and accept the Windows elevation prompt. The setup executable supplies its
own native Windows PowerShell 5.1 host. It uses the same installer as the paired ZIP and does not require PowerShell 7
or an installed PowerShell Archive module.

For local scripting, extract `soloterm-win-x64.zip` and run the bundled `Install-Windows.ps1 -PublishDirectory .\\payload`
from an administrator PowerShell. If that shell is 32-bit on x64 Windows, the script forwards to native PowerShell.

The installer places complete releases in Program Files. It switches the common Start Menu shortcut, the machine PATH entry and the two console servers after staging the release. Re-run the same command to install a new release. The original per-user PowerShell installer remains available for direct-launch builds.

Both x64 framework-dependent launchers use the registered machine-wide x64 .NET root or the Program Files .NET root.
They use `LatestMajor` roll-forward to resolve the highest installed compatible .NET major, starting at .NET 10,
and share the same host for direct and COM activation.
The installer checks both launchers as the current interactive account and verifies that the staged release can run.
Close SoloTerm sessions using any release this upgrade would retire, then run Setup. If a release is in use, Setup
reports the blocker and keeps the current installation. After activation it removes idle superseded payloads.
New launches may pause at the activation boundary. If a launch is refused while Setup is running, retry after it finishes.
From administrator PowerShell, `Install-Windows.ps1 -Operation RetireSuperseded` cleans up idle older payloads without
changing the active version. After confirming a replacement, retire owned copies of the superseded installer package.
Recover from a shipped regression by installing a newer verified release. Windows Terminal restoration stays available.

The installer registers Sologub's Terminal as an option in the Windows default terminal picker. In Windows Terminal, open Settings, select Startup, and choose Sologub's Terminal under **Default terminal application**. Launch a new console executable to use it. You can keep using the separate `soloterm` command and the Windows Terminal alias.

The stable console launcher and SoloTerm default-terminal host from the same release can release a redundant graphical
launcher console. The delegated host must identify its original client explicitly; sole console membership does not
establish ownership of a caller-provided PTY. Direct launch waits for its initial panes to start or show their saved actions,
and successful forwarding waits for admission, before releasing that console. Startup errors retain their diagnostic.
The alias still returns the release process's final status. Forwarded redundant alias panes retire even with Keep open;
ordinary console clients retain their exit policy. Older peers and consoles owned by other hosts remain attached.

Run the published `Uninstall-Windows.ps1` from administrator PowerShell. Uninstall removes its launcher, PATH entry and registrations. When SoloTerm still owns the current user's default, it restores the choice recorded before picker registration. Application settings are kept.

### Build the Windows release assets

Fetch OpenConsole tag `v1.25.3131.0` from the Microsoft Terminal repository. Pass its checkout, the Visual Studio MSBuild executable, NuGet, the x64 Windows SDK bin directory and a fresh output directory to `Windows/Build-WindowsRelease.ps1`. The builder uses a separate checkout and applies `Windows/OpenConsole.patch`. It produces `windows-signing-request.zip` containing every shipped first-party executable and DLL, preserving paths relative to the release archive, plus `windows-release.json` for completion. Transfer the request to the authorized signing custodian with the release version, source revision and archive SHA-256.

Extract the returned signed ZIP into a separate directory, preserving paths. Run `Windows/Complete-WindowsRelease.ps1` with `-ReleaseDirectory`, `-SignedFilesDirectory` and `-WindowsSdkBin`. It verifies timestamped SeriousBit Srl Authenticode signatures and unchanged PE content for the complete response before replacing producer inputs. It then creates `soloterm-win-x64.zip`, `Install-Windows.ps1` and `Uninstall-Windows.ps1`. Third-party binaries retain their existing signatures; the terminal picker uses its separate certificate. For a local test run the archived installer with `-PublishDirectory` pointing to the extracted `payload` directory.

Pass `-InnoSetupCompiler` with Inno Setup 7's `ISCC.exe` to the completion command to also build `setup-unsigned/SoloTerm-Setup-x64.exe`. Transfer that file and its SHA-256 to the signing custodian separately. After receiving the signed Setup in a separate directory, run `Windows/Build-WindowsSetup.ps1 -OutputDirectory RELEASE -SignedFilesDirectory RETURNED -WindowsSdkBin SDK`. This verifies its signature and unchanged installer content, then writes the final `SoloTerm-Setup-x64.exe`. Neither producer stage contacts a signing service or publishes media.

For the picker metadata package, pass the thumbprint of a local code-signing certificate with subject `CN=Sologub Terminal Picker`. Keep that private key in the signing machine's certificate store. The release archive includes its public certificate for the installer's picker registration.

## macOS

SoloTerm → About SoloTerm shows the app version and its UTC build timestamp. Set `SoloTermBuildTimestamp` to the same UTC timestamp for the three publishes if the paired release needs a shared build timestamp.

Build paired media from one source and version with the .NET SDK and Apple command-line tools. Use `osx-arm64` with `arm64` on Apple silicon, or `osx-x64` with `x86_64` on Intel. For the framework-dependent apphost, publish for that RID with `--self-contained false`, `-p:AppHostDotNetSearch=Global` and `-p:RollForward=LatestMajor`. Place that publish's `SoloUI.Terminal` in the RID's `framework-dependent` directory. On Apple silicon, copy the published `native/osx-arm64/libqjs.dylib` into the same payload line at that relative path.

Publish the portable managed application once, without a RID, with `--self-contained false -p:UseAppHost=false -p:RollForward=LatestMajor`. Place its managed DLLs, dependency and runtime configuration files, and entire `licenses/` directory in `payload/managed/`. Both installed lines receive the notices from that media directory.

Publish the NativeAOT build for the matching RID with `-p:SoloTermNativeAot=true` and place its `SoloUI.Terminal` in the RID's `native-aot` directory. Build `Platform/Unix/pty.c` with the same architecture as `soloui-pty` in the RID's `common` directory.

Place the published `shell-integration/zsh/` directory beside the common PTY helper, retaining its dotfiles.

Place the published `extensions/` directory beside the common helper. Installer moves it into `Contents/Resources/extensions` and keeps the framework-dependent dylib beside the apphost under `Contents/MacOS/native/osx-arm64/`. The Apple silicon NativeAOT publish links the tracked archive directly. To rebuild the Apple silicon QuickJS-ng 0.16.2 libraries with the vendored shim, run `bash vendor/QuickJS.Aot/QuickJS.Aot/native/build.sh osx-arm64` on a Mac with Apple command-line tools.

```sh
sh apps/SoloUI.Terminal/Packaging/package-macos.sh payload \
  apps/SoloUI.Terminal/Assets/soloterm.icns 1.0.8 Sologub-Terminal.pkg
```

Open the resulting package in Installer on the running macOS volume. It matches the architecture, selects and records the payload line at first install, and retains the line during upgrades. Open SoloTerm from Applications or Spotlight, or run `/usr/local/bin/soloterm`. Both run `/Applications/SoloTerm.app`, which is the application itself. An upgrade stages the new contents beside it and exchanges them atomically with the bundle's `Contents`, so the bundle keeps its path and identity. Dock items, Spotlight and LaunchServices therefore show one SoloTerm before and after updates. Opening SoloTerm from Finder, Spotlight or the Dock while it runs brings the running instance to the front, as for any macOS application; `soloterm` and the New Tab and New Window commands open more terminals.

The installer refuses while SoloTerm runs from the bundle: a process whose executable lies inside it, by `lsof`'s first text mapping or by the kernel's path, blocks the upgrade, and so does a process it cannot identify. A process that only reads or maps a file there, such as `spindump`, does not. An upgrade from the launcher layout of 1.0.71 to 1.0.75 also rewrites SoloTerm's own `soloterm` command and removes the launcher, the versioned releases and the `Sologub's Terminal.app` link. It leaves Dock items alone: an item kept from that layout points at a removed release and is removed by hand once.

The shared terminal artwork is `Assets/soloterm.svg`. The ICO and ICNS contain raster versions of that artwork for the platform launch entries.


### Windows shortcuts and PowerShell

Pin SoloTerm from its current window or its Start shortcut. Both use the stable launcher installed in Program Files. A pin created by older releases can point directly into that release's directory. Unpin the old item and pin SoloTerm again from the updated window or Start menu. Existing shells keep the PATH they inherited. Start a fresh shell or use the full path to the installed command launcher.

The saved Windows Terminal choice can be restored through the updater.

The Windows release builder includes the Microsoft-signed PSReadLine 2.4.5 module and its upstream BSD notice from the PowerShell Gallery. Pass the exact Gallery package with `-PowerShellReadLinePackage` for an offline build. See [Windows PowerShell editor selection](../../../docs/terminal-shell-integration.md#windows-powershell-editor-selection) for runtime behavior.

## Stable update feed

The installed Windows, Linux and macOS GUI checks `/updates/stable.json` on `https://soloterm.seriousbit.com` after usable startup and every 15 minutes. Schema version 1 has a `releases` array. Each entry names `platform` (`windows`, `linux` or `macos`), `architecture` (`x64` or `arm64`), `runtime` (`paired`, `native-aot` or `framework-dependent`), a three-part `version`, immutable `path` and exact positive `sizeBytes`. Windows paired Setup is `/releases/windows-x64/VERSION/SoloTerm-Setup-x64.exe`; Linux signed media is `/releases/linux-ARCH/VERSION/soloterm-update.zip`. A single-line Linux archive must advertise that line, never `paired`. Merge platform entries when publishing; never replace another platform's metadata.

Selection, bounded download and durable verified staging are shared by automatic discovery and the optional status dialog. Windows verifies Authenticode publisher and signed product version using native Windows PowerShell 5.1. Linux verifies the signed archive with the installed release key, exact version, architecture and required runtime payload. A failed or partial download cannot become ready. Standard installed roots and their active release/runtime markers qualify automatic operation; CLI information, development and portable launches do not.

Normal application retirement hands a ready stage to the existing platform updater. Quiet Windows Setup still requires normal UAC authorization and refuses live release holders. Linux keeps the signed transaction and PolicyKit boundary; user installations retain the same bootstrap and trust under their installation. Failed or declined activation leaves the stage available for a later normal exit/restart. Publication, verified staging and active installation are separate states. Signed immutable release files are never overwritten.

Windows confirmed close and the stable launchers share an admission boundary. A normal reopen waits for the retiring owner and its coordinator, then selects the active installation. A genuinely busy installation releases that boundary with the verified update still pending. Information-only version queries remain diagnostics of the active payload, not activation requests. Linux durable state includes the qualified installation root, architecture and runtime, so system and per-user installations do not share cancellation or activation records. Unix cancellation and commitment to apply take the same native writer claim.

The Windows coordinator joins another installed process only while its own readiness event identifies confirmed retirement. That bounded join holds no stage writer; live console clients and other unconfirmed holders defer immediately. The status panel reads installer ownership independently of the writer, including from a newly opened process, and distinguishes applying from temporary stage contention.

macOS uses the existing stable-bundle paired installer, enclosed in the same signed release ZIP format and authorized by the existing embedded release key. An architecture-specific entry has platform `macos`, runtime `paired` and path `/releases/macos-ARCH/VERSION/soloterm-update.zip`. Its `release.txt` target is `osx-ARCH`. The only payload entries are `installer/osx-ARCH/SoloTerm.pkg` and `SoloTerm.pkg.sig` beside it. The latter is an ASN.1 DER ECDSA SHA-256 signature of the installer bytes under the same release key. The ordinary archive signature covers metadata and both files. This product signature does not claim an Apple Developer ID signature or notarization.

Build the real paired native package first with `package-macos.sh`, then place it under `PAYLOAD/installer/osx-ARCH/SoloTerm.pkg`. Create its signed envelope with `python3 Packaging/Linux/sign-update.py --macos-package osx-ARCH VERSION PAYLOAD PRIVATE_KEY.pem soloterm-update.zip` from the terminal project directory. Native package generation still requires the existing Apple SDK, compiler and pkgbuild producer; a managed cross-publish is not the complete native package.

The macOS app verifies the envelope, detached signature and native package identifier/version before Ready. The installer retains the trusted public key under root-owned app Resources. Normal-exit activation uses a bounded out-of-bundle coordinator and normal administrator authorization, verifies an immutable root-owned package snapshot with that installed key, then invokes the existing installer transaction. It preserves the recorded runtime, stable Applications and command identity, and refuses live bundle holders. Linux and macOS coordinators share durable staging with the visible Settings action; Windows retains its native PowerShell coordinator. Across processes, normal exit reads the durable ready record, and a Cancel action may cancel only the version it displayed.
