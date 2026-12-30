param([switch]$Test, [string]$Out = 'dist')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (![IO.Path]::IsPathRooted($Out)) { $Out = Join-Path $root $Out }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path
$exe = Join-Path $Out 'DIMDesk.exe'

$references = 'System', 'System.Core', 'System.Numerics', 'System.Security', 'System.Net.Http', 'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Xml', 'System.Xaml', 'System.Printing',
    'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework', 'WPF\ReachFramework', 'WPF\UIAutomationProvider', 'WPF\UIAutomationTypes'
$arguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug:pdbonly', '/codepage:65001', '/warn:3', '/main:DIMDesk.Program',
    "/out:`"$exe`"", "/win32icon:`"$root\res\dimdesk.ico`"", "/win32manifest:`"$root\res\app.manifest`"")
foreach ($name in $references) {
    $dll = Join-Path $framework "$name.dll"
    if (!(Test-Path $dll)) { $dll = Join-Path $framework "WPF\$name.dll" }
    $arguments += "/reference:`"$dll`""
}
# 자원 이름은 res 아래 경로다
foreach ($file in Get-ChildItem (Join-Path $root 'res') -Recurse -File) {
    if ($file.Name -eq 'app.manifest') { continue }
    $arguments += "/resource:`"$($file.FullName)`",`"$($file.FullName.Substring($root.Length + 5).Replace('\', '/'))`""
}
foreach ($folder in 'src', 'tests') {
    if (Test-Path (Join-Path $root $folder)) { $arguments += Get-ChildItem (Join-Path $root $folder) -Recurse -Filter *.cs -File | ForEach-Object { "`"$($_.FullName)`"" } }
}
$response = Join-Path $Out 'DIMDesk.rsp'
[IO.File]::WriteAllLines($response, $arguments, (New-Object Text.UTF8Encoding $true))
& (Join-Path $framework 'csc.exe') /noconfig "@$response"
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Remove-Item $response

if ($Test) {
    $data = Join-Path $root "build\test-data-$PID"
    $before = $env:DIMDESK_DATA
    $env:DIMDESK_DATA = $data
    try { $process = Start-Process -FilePath $exe -ArgumentList '--self-test' -PassThru -Wait }
    finally { $env:DIMDESK_DATA = $before }
    if (!(Test-Path (Join-Path $data 'self-test-results.json'))) {
        # 끝 줄이 없으면 밖에서 강제로 끈 것이다. 마지막 줄이 돌던 테스트다
        Get-ChildItem (Join-Path $data 'logs') -Filter *.log -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1 | ForEach-Object { Get-Content $_.FullName -Encoding UTF8 -Tail 30 }
        throw "Self test stopped: exit code $($process.ExitCode)"
    }
    $results = @(Get-Content (Join-Path $data 'self-test-results.json') -Encoding UTF8 -Raw | ConvertFrom-Json)
    # Windows PowerShell 은 배열을 한 덩어리로 넘긴다
    if ($results.Count -eq 1 -and $results[0] -is [array]) { $results = $results[0] }
    $failed = @($results | Where-Object { !$_.ok })
    foreach ($item in $failed) { Write-Output "FAIL $($item.name)`n$($item.error)" }
    Write-Output "tests $($results.Count), failed $($failed.Count)"
    if ($process.ExitCode -ne 0) { throw 'Self test failed' }
    Remove-Item $data -Recurse -Force
}
Get-Item $exe | Select-Object FullName, Length
