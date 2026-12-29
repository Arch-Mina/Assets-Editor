$log = Join-Path $PSScriptRoot "../Assets Editor/obj/editor-$(Get-Date -Format yyyyMMdd-HHmmss-fff).log"
Write-Host "Log: $log"
dotnet exec "Assets Editor.dll" @args 2>&1 | Tee-Object -FilePath $log
$code = $LASTEXITCODE
"Exit code: $code" | Tee-Object -FilePath $log -Append
exit $code
