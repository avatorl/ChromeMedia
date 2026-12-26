# Builds the ZIP file for a GitHub release: the app and the relay, each as one file with .NET built in, and the extension.
# Run it with PowerShell 7 in the project folder. The result is publish\ChromeMedia-<version>.zip. Nothing is uploaded.
$ErrorActionPreference = 'Stop'
# Makes the script stop when "dotnet" reports a failure, too.
$PSNativeCommandUseErrorActionPreference = $true

$version = ([xml](Get-Content "$PSScriptRoot\ChromeMedia.csproj")).Project.PropertyGroup.Version
$output = "$PSScriptRoot\publish"
$folder = "$output\ChromeMedia"
$zip = "$output\ChromeMedia-$version.zip"

# WARNING: deletes the results of the previous run, so that no old file gets into the ZIP. The path is fixed and lies
# within this project; the "publish" folder contains nothing but such results.
if (Test-Path $output) { Remove-Item $output -Recurse -Force }

# The app. This also copies the "extension" folder next to it.
dotnet publish "$PSScriptRoot\ChromeMedia.csproj" -c Release -r win-x64 --self-contained -o $folder `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
# The relay. Leaving out the unused parts of .NET ("trimming") makes it much smaller. WPF doesn't allow that for the app.
dotnet publish "$PSScriptRoot\Relay\ChromeMediaRelay.csproj" -c Release -r win-x64 --self-contained -o $folder `
    -p:PublishSingleFile=true -p:PublishTrimmed=true
Copy-Item "$PSScriptRoot\LICENSE" $folder

# Stop if a part is missing. Without any one of these the app can't connect to Chrome.
foreach ($part in 'ChromeMedia.exe', 'ChromeMediaRelay.exe', 'extension\manifest.json', 'extension\background.js', 'extension\youtube.js') {
    if (-not (Test-Path "$folder\$part")) { throw "The release is incomplete: $part is missing. Look for errors in the build output above." }
}

# The ZIP contains one folder, "ChromeMedia", so that unpacking it doesn't scatter files.
Compress-Archive $folder $zip
Get-ChildItem $folder -Recurse -File | ForEach-Object { '{0,8:n1} MB  {1}' -f ($_.Length / 1MB), $_.FullName.Substring($output.Length + 1) }
"Created $zip"
"SHA-256: $((Get-FileHash $zip).Hash.ToLower())"
