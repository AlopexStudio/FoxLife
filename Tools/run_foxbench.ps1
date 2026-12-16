param(
    [Parameter(Mandatory = $true)][string]$OutputRoot,
    [Parameter(Mandatory = $true)][string]$Revision,
    [int]$Runs = 3,
    [string]$PlayerPath,
    [switch]$RequireDrawCalls,
    [switch]$Unlimited,
    [switch]$ExportReference
)

$ErrorActionPreference = 'Stop'
if ($Runs -lt 1) { throw 'Число прогонов должно быть положительным.' }
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$exe = Join-Path $project 'Build\FoxLife\FoxLife.exe'
if ($PlayerPath) { $exe = (Resolve-Path -LiteralPath $PlayerPath).Path }
if (-not (Test-Path -LiteralPath $exe)) { throw 'Сначала соберите FoxLife.' }
$root = [IO.Path]::GetFullPath($OutputRoot)
if ([IO.Path]::GetPathRoot($root) -ne 'D:\') { throw 'Размещайте результаты на диске D:.' }
if (Test-Path -LiteralPath $root) { throw 'Укажите новую папку результатов.' }
[IO.Directory]::CreateDirectory($root) | Out-Null

for ($i = 1; $i -le $Runs; $i++) {
    $dir = Join-Path $root ("run-{0}" -f $i)
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $log = Join-Path $dir 'player.log'
    $arguments = @('-screen-width', '1600', '-screen-height', '900', '-screen-fullscreen', '0',
        '-force-d3d11', '-logFile', ('"{0}"' -f $log), '-foxbench', ('"{0}"' -f $dir),
        '-foxbench-revision', $Revision)
    if ($Unlimited) { $arguments += '-foxbench-unlimited' }
    if ($ExportReference -and $i -eq 1) { $arguments += '-foxbench-export' }
    # Игровое окно должно рисоваться на экране для измерения GPU и вызовов отрисовки.
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Normal -Wait -PassThru
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $dir 'report.json'))) {
        throw "Прогон $i завершился с кодом $($process.ExitCode). См. $log"
    }
    $report = Get-Content -LiteralPath (Join-Path $dir 'report.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $report.completed -or $report.width -ne 1600 -or $report.height -ne 900 -or
        $report.allFrames.vertices -eq $null -or $report.allFrames.vertices.median -le 0 -or
        ($RequireDrawCalls -and ($report.allFrames.drawCalls -eq $null -or $report.allFrames.drawCalls.median -le 0))) {
        throw "Прогон $i не подтвердил разрешение и отрисовку. См. $log"
    }
    Write-Output "Прогон $i завершён, результаты в $dir"
}
