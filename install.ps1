# Publish K7 Mix into C:\TKHN\K7Mix. Settings stay under
# %LOCALAPPDATA%\K7Mix; mixes it authors stay wherever they already live.

[CmdletBinding()]
param(
    [string]$InstallRoot
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$sync = 'L:\Sync'
if (-not (Test-Path -LiteralPath (Join-Path $sync 'CompanionFamily.ps1'))) {
    $sync = Join-Path $repo '..\..\..\..\Sync'
}

. (Join-Path $sync 'CompanionFamily.ps1')

if ($InstallRoot) {
    Write-Warning "InstallRoot override is no longer the standard. Publishing via the TKHN family."
}

$null = Publish-CompanionApp `
    -App K7Mix `
    -Project (Join-Path $repo 'src\K7Mix\K7Mix.csproj') `
    -RepoRoot $repo `
    -SelfContained

# A double-clicked .k7m opens in the installed copy. Windows keeps the owner's
# own choice of program under Applications\K7Mix.exe, whichever copy it was made
# with, so that entry is pointed at the installed one too.
$exe = Join-Path (Get-CompanionInstallDir -App K7Mix) 'K7Mix.exe'
$classes = 'HKCU:\Software\Classes'
foreach ($key in "$classes\K7Mix.Tape", "$classes\Applications\K7Mix.exe") {
    $null = New-Item -Path "$key\shell\open\command" -Force
    Set-Item -Path "$key\shell\open\command" -Value "`"$exe`" `"%1`""
}
Set-Item -Path "$classes\K7Mix.Tape" -Value 'K7 Mix tape'
$null = New-Item -Path "$classes\K7Mix.Tape\DefaultIcon" -Force
Set-Item -Path "$classes\K7Mix.Tape\DefaultIcon" -Value "`"$exe`",0"
$null = New-Item -Path "$classes\.k7m\OpenWithProgids" -Force
Set-Item -Path "$classes\.k7m" -Value 'K7Mix.Tape'
$null = New-ItemProperty -Path "$classes\.k7m\OpenWithProgids" -Name 'K7Mix.Tape' -Value '' -Force
Add-Type -Namespace K7Mix -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);'
[K7Mix.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero) # associations changed
Write-Host ".k7m files open in $exe"
