$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw '找不到 .NET Framework 4.x 的 64 位 C# 编译器。'
}

$out = Join-Path $PSScriptRoot 'build'
$null = New-Item -ItemType Directory -Path $out -Force
$tool = Join-Path $out 'GenerateIcon.exe'
$icon = Join-Path $out 'CampusNetSwitch.ico'
$program = Join-Path $out 'CampusNetSwitch.exe'

$options = @('/nologo', '/codepage:65001', '/langversion:5', '/warn:4', '/warnaserror+', '/optimize+')
& $compiler @options /target:exe /r:System.Drawing.dll "/out:$tool" (Join-Path $PSScriptRoot 'GenerateIcon.cs')
if ($LASTEXITCODE -ne 0) { throw '图标工具编译失败。' }
& $tool $icon
if ($LASTEXITCODE -ne 0) { throw '图标生成失败。' }

& $compiler @options /target:winexe /platform:x64 '/r:System.Drawing.dll' '/r:System.Windows.Forms.dll' '/r:System.Management.dll' '/r:System.ServiceProcess.dll' '/r:Microsoft.CSharp.dll' "/out:$program" "/win32icon:$icon" "/win32manifest:$PSScriptRoot\app.manifest" (Join-Path $PSScriptRoot 'Program.cs') (Join-Path $PSScriptRoot 'Firewall.cs') (Join-Path $PSScriptRoot 'WindowsNetwork.cs')
if ($LASTEXITCODE -ne 0) { throw '应用程序编译失败。' }

Get-Item -LiteralPath $program
