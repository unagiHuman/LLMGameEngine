#Requires -Version 7
if(-not $env:ENGINE_BINARY_SDK_RECEIPT_NONCE){throw 'SESSION_NONCE_MISSING'}
Write-Host 'SESSION_STDIN_READY'
if([Console]::ReadLine() -cne 'probe'){throw 'SESSION_STDIN_MISMATCH'}
Write-Host 'SESSION_STDIN_PASS'
