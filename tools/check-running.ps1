# Dev helper: shows whether Pulsewall and Explorer are responding, and the end of Pulsewall's log.
Get-Date
Get-Process explorer, Pulsewall -ErrorAction SilentlyContinue | Select-Object Name, Id, Responding, CPU, StartTime | Format-Table -AutoSize
Get-Content (Join-Path $env:LOCALAPPDATA 'Pulsewall\log.txt') -Tail 5
