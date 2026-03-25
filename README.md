# NativeSubtitleExePatcher

Small C# CLI for patching `ShippingPC-BmGame.exe` in Batman: Arkham Asylum GOTY.

Current supported patches:

- `patch-bink-subtitles`
  - legacy brightness-style Bink subtitle scale patch
- `patch-bink-text-scale`
  - patches the native text helper used by Bink subtitles and other HUD text
  - supports `--global`
  - current working mode for larger centered subtitles/tips is `--global --scale-multiplier 1.5`
- `verify-bink-subtitles`
- `verify-bink-text-scale`

## Build

```powershell
dotnet build .\NativeSubtitleExePatcher.csproj -c Release
```

## Usage

Patch a clean executable:

```powershell
dotnet .\bin\Release\net8.0\NativeSubtitleExePatcher.dll patch-bink-text-scale `
  --exe "D:\steam\steamapps\common\Batman Arkham Asylum GOTY\Binaries\ShippingPC-BmGame.exe" `
  --scale-multiplier 1.5 `
  --global
```

Verify the patch:

```powershell
dotnet .\bin\Release\net8.0\NativeSubtitleExePatcher.dll verify-bink-text-scale `
  --exe "D:\steam\steamapps\common\Batman Arkham Asylum GOTY\Binaries\ShippingPC-BmGame.exe"
```

## Notes

- The project assumes the retail Windows executable layout used during investigation.
- Hook/cave RVAs are hardcoded in [Program.cs](./Program.cs).
- Always keep an untouched backup of the original executable before patching.
