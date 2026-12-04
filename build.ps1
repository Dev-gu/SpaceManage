# Builds SpaceManage.exe (self-contained, single file) into .\publish
# Requires the .NET 8 SDK: winget install Microsoft.DotNet.SDK.8
$ErrorActionPreference = "Stop"
dotnet publish "$PSScriptRoot\src\SpaceManage\SpaceManage.csproj" -c Release -r win-x64 -o "$PSScriptRoot\publish"
Write-Host "`nDone: $PSScriptRoot\publish\SpaceManage.exe"
