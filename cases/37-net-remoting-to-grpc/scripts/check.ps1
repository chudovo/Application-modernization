# Starts one of the three servers, runs the checks and the timings against it with the given client, stops the server.
#   scripts/check.ps1 remoting   net48
#   scripts/check.ps1 after      net48   -Expect "D1,D2,D3"
#   scripts/check.ps1 first-port net10.0 -Expect "N1,..." -MayFail "E1,E2"
param(
    [Parameter(Mandatory)][ValidateSet("remoting", "first-port", "after")][string]$Target,
    [ValidateSet("net48", "net10.0")][string]$Client = "net10.0",
    [string]$Expect = "",
    [string]$MayFail = ""
)
$root = Split-Path $PSScriptRoot
$env:LEASE_SECONDS = "3"   # lease of a remoted pick list and idle time of its successor; the default is 300
$env:SLOW_SECONDS = "8"
$log = Join-Path $root "$Target-$Client.log"
Remove-Item $log, "$log.err" -ErrorAction SilentlyContinue

switch ($Target) {
    "remoting" {
        $env:PORT = "8085"; $address = "tcp://localhost:8085/Warehouse.rem"
        $server = Start-Process (Join-Path $root "before/Warehouse.Server/bin/Release/net48/Warehouse.Server.exe") -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru
    }
    "first-port" {
        $env:PORT = "5086"; $address = "https://localhost:5086"; $env:CERT_FILE = Join-Path $root "first-port.cer"
        $server = Start-Process dotnet -ArgumentList (Join-Path $root "first-port/Warehouse.Grpc/bin/Release/net10.0/Warehouse.Grpc.dll") -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru
    }
    "after" {
        $env:PORT = "5085"; $address = "https://localhost:5085"; $env:CERT_FILE = Join-Path $root "after.cer"
        $server = Start-Process dotnet -ArgumentList (Join-Path $root "after/Warehouse.Grpc/bin/Release/net10.0/Warehouse.Grpc.dll") -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru
    }
}
foreach ($i in 1..120) {
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern "Warehouse" -Quiet)) { break }
    Start-Sleep -Milliseconds 500
}
Get-Content $log

$checks = if ($Client -eq "net48") { , @((Join-Path $root "checks/bin/Release/net48/Checks.exe")) } else { , @("dotnet", (Join-Path $root "checks/bin/Release/net10.0/Checks.dll")) }
$arguments = @($Target, $address)
if ($Expect) { $arguments += @("--expect-failures", $Expect) }
if ($MayFail) { $arguments += @("--may-fail", $MayFail) }

$command = $checks[0]; $rest = @($checks | Select-Object -Skip 1)
& $command @rest @arguments
$result = $LASTEXITCODE
""
& $command @rest $Target $address bench

Stop-Process -Id $server.Id -Force
if ($result -ne 0) { Get-Content $log, "$log.err" -ErrorAction SilentlyContinue | Select-Object -Last 60 }
exit $result
