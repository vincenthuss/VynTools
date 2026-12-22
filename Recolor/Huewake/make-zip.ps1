# Builds the zip for friends: Huewake.exe on top, everything else in "files".
# Usage: pwsh -File make-zip.ps1 -Out <new empty folder>
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
if (Test-Path $Out) { throw "$Out already exists" }
$top = "$Out\Huewake"; $files = "$top\files"
dotnet publish "$PSScriptRoot\Huewake.csproj" -c Release -r win-x64 --self-contained -p:DebugType=none -o $files
if ($LASTEXITCODE) { throw 'build failed' }
if (Test-Path "$files\data") { throw 'personal settings in the build' }

# The exe has the path of its dll written inside, with room for a longer one. Point it into "files".
$bytes = [IO.File]::ReadAllBytes("$files\Huewake.exe")
$text = [Text.Encoding]::Latin1.GetString($bytes)
$old = "Huewake.dll`0`0`0`0`0`0`0`0"
$at = $text.IndexOf($old, [StringComparison]::Ordinal)
if ($at -lt 0 -or $text.IndexOf($old, $at + 1, [StringComparison]::Ordinal) -ge 0) { throw 'dll path not found exactly once' }
$new = [Text.Encoding]::UTF8.GetBytes("files\Huewake.dll")
for ($i = 0; $i -lt $new.Length; $i++) {
    if ($i -ge 11 -and $bytes[$at + $i] -ne 0) { throw 'no room for the path' }
    $bytes[$at + $i] = $new[$i]
}
[IO.File]::WriteAllBytes("$top\Huewake.exe", $bytes)
Remove-Item "$files\Huewake.exe"
[IO.Compression.ZipFile]::CreateFromDirectory($top, "$Out\Huewake.zip", 'Optimal', $true)
