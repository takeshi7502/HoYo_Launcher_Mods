# Chay trong PowerShell, tai thu muc alya-csharp-pet
# Yeu cau: git, .NET 10 SDK
$ErrorActionPreference = "Stop"
if (-not (Test-Path ".\Live2DCSharpSDK")) {
    git clone --depth 1 https://github.com/Hakoyu/Live2DCSharpSDK.git Live2DCSharpSDK
}
if (-not (Test-Path ".\AlyaPet\Live2DCubismCore.dll")) {
    Write-Host ""
    Write-Host "THIEU Live2DCubismCore.dll" -ForegroundColor Yellow
    Write-Host "Tai 'Cubism SDK for Native' tu trang Live2D (chap nhan giay phep), lay file trong Core\dll\windows (ban x86_64)"
    Write-Host "roi chep vao thu muc AlyaPet\"
    exit 1
}
dotnet build .\AlyaPet\AlyaPet.csproj -c Release
Write-Host "Chay: dotnet run --project .\AlyaPet -c Release"
