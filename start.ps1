param([int]$Port = 8730, [switch]$Open)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot
$url = "http://localhost:$Port/"
# 이미 켜져 있으면 새로 켜지 않고 화면만 엽니다.
try { $up = (Invoke-RestMethod -Uri ($url + 'api/status') -TimeoutSec 3).nextRun } catch { $up = $null }
if ($up) { Write-Host "이미 켜져 있습니다: $url"; if ($Open) { Start-Process $url }; exit 0 }
$code = ('server.cs', 'places.cs' | ForEach-Object { [IO.File]::ReadAllText((Join-Path $PSScriptRoot $_), [Text.Encoding]::UTF8) }) -join "`n"
Add-Type -TypeDefinition $code -Language CSharp -ReferencedAssemblies 'System', 'System.Core', 'System.Net.Http', 'System.Xml', 'System.Web.Extensions'
try { [Segye.Program]::Run($root, $Port, [bool]$Open) }
catch { Write-Host "켜지 못했습니다. 다른 프로그램이 $Port 번 포트를 쓰고 있을 수 있습니다: $($_.Exception.GetBaseException().Message)"; exit 1 }