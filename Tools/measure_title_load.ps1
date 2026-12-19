param(
    [Parameter(Mandatory = $true)][string]$PlayerPath,
    [Parameter(Mandatory = $true)][string]$OutputRoot,
    [Parameter(Mandatory = $true)][string]$Revision,
    [int]$Runs = 3
)

$ErrorActionPreference = 'Stop'
if ($Runs -lt 1) { throw 'Число прогонов должно быть положительным.' }
$exe = (Resolve-Path -LiteralPath $PlayerPath).Path
$root = [IO.Path]::GetFullPath($OutputRoot)
if (Test-Path -LiteralPath $root) { throw 'Укажите новую папку результатов.' }
[IO.Directory]::CreateDirectory($root) | Out-Null
$results = @()

for ($i = 1; $i -le $Runs; $i++) {
    $dir = Join-Path $root ("run-{0}" -f $i)
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $arguments = @('-screen-width', '1600', '-screen-height', '900', '-screen-fullscreen', '0',
        '-force-d3d11', '-logFile', ('"{0}"' -f (Join-Path $dir 'player.log')),
        '-foxshots', ('"{0}"' -f $dir))
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Normal -PassThru
    $ready = $false
    try {
        while ($clock.Elapsed.TotalSeconds -lt 180 -and -not $process.HasExited) {
            $log = Join-Path $dir 'run.log'
            if ((Test-Path -LiteralPath $log) -and
                (Select-String -LiteralPath $log -SimpleMatch 'visual.title-frame [passed]' -Quiet -ErrorAction SilentlyContinue)) {
                $clock.Stop()
                $ready = $true
                break
            }
            Start-Sleep -Milliseconds 100
        }
        if (-not $ready) { throw "Титульный экран не подтверждён. См. $dir" }
        $results += [ordered]@{ run = $i; milliseconds = $clock.ElapsedMilliseconds }
        Write-Output "Прогон $i, $($clock.ElapsedMilliseconds) мс"
    }
    finally {
        if (-not $process.HasExited) {
            $process.CloseMainWindow() | Out-Null
            if (-not $process.WaitForExit(5000)) { $process.Kill(); $process.WaitForExit() }
        }
        $process.Dispose()
    }
}
[ordered]@{
    revision = $Revision
    width = 1600
    height = 900
    graphicsApi = 'Direct3D11'
    endpoint = 'visual.title-frame [passed]'
    runs = $results
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $root 'summary.json') -Encoding utf8
