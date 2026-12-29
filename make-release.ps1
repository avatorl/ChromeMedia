# Builds the ZIP file for a GitHub release: the app and the relay, each as one file with .NET built in, and the extension.
# Run it with PowerShell 7 in the project folder. The result is publish\ChromeMedia-<version>.zip. Nothing is uploaded.
# It can run while the app is in use, also if that is the copy in publish\ChromeMedia: that folder is not touched.
$ErrorActionPreference = 'Stop'
# Makes the script stop when "dotnet" reports a failure, too.
$PSNativeCommandUseErrorActionPreference = $true

$version = ([xml](Get-Content "$PSScriptRoot\ChromeMedia.csproj")).Project.PropertyGroup.Version
$output = "$PSScriptRoot\publish"
$work = "$PSScriptRoot\obj\release"
$folder = "$work\ChromeMedia"
$zip = "$output\ChromeMedia-$version.zip"

# WARNING: deletes the results of the previous run, so that no old file gets into the ZIP. Both paths are fixed and lie
# within this project: a working folder that only this script uses, and the ZIP file of this same version.
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force $output | Out-Null

# The app. This also copies the "extension" folder next to it.
dotnet publish "$PSScriptRoot\ChromeMedia.csproj" -c Release -r win-x64 --self-contained -o $folder `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
# The relay. Leaving out the unused parts of .NET ("trimming") makes it much smaller. WPF doesn't allow that for the app.
dotnet publish "$PSScriptRoot\Relay\ChromeMediaRelay.csproj" -c Release -r win-x64 --self-contained -o $folder `
    -p:PublishSingleFile=true -p:PublishTrimmed=true
Copy-Item "$PSScriptRoot\LICENSE" $folder

# Stop if a part is missing. Without any one of these the app can't connect to Chrome.
foreach ($part in 'ChromeMedia.exe', 'ChromeMediaRelay.exe', 'extension\manifest.json', 'extension\background.js', 'extension\youtube.js', 'extension\icon.png', 'extension\icon-quiet.png') {
    if (-not (Test-Path "$folder\$part")) { throw "The release is incomplete: $part is missing. Look for errors in the build output above." }
}

# The ZIP contains one folder, "ChromeMedia", so that unpacking it doesn't scatter files.
Compress-Archive $folder $zip
Get-ChildItem $folder -Recurse -File | ForEach-Object { '{0,8:n1} MB  {1}' -f ($_.Length / 1MB), $_.FullName.Substring($work.Length + 1) }
"Created $zip"
"SHA-256: $((Get-FileHash $zip).Hash.ToLower())"
