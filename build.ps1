$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "未找到 Windows 自带的 .NET Framework 4.x 编译器 (csc.exe)"
}

$icon = Join-Path $root "AppIcon.ico"
if (-not (Test-Path $icon)) {
    $iconGenExe = Join-Path $root "tools\IconGen.exe"
    & $csc /nologo /optimize+ /r:System.Drawing.dll /out:"$iconGenExe" (Join-Path $root "tools\IconGen.cs")
    if ($LASTEXITCODE -ne 0) { throw "编译图标生成器失败" }
    & $iconGenExe $icon (Join-Path $root "AppIcon.png")
    Remove-Item $iconGenExe -Force -ErrorAction SilentlyContinue
}

$outExe = Join-Path $root "系统录音.exe"
$src1 = Join-Path $root "RecorderApp.cs"
$src2 = Join-Path $root "AudioEditor.cs"

& $csc /nologo /target:winexe /optimize+ /utf8output "/win32icon:$icon" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/out:$outExe" "$src1" "$src2"

if ($LASTEXITCODE -ne 0) {
    throw "编译 系统录音.exe 失败"
}

$fi = Get-Item $outExe
Write-Host ("构建完成：{0} ({1:N0} 字节)" -f $fi.FullName, $fi.Length)
