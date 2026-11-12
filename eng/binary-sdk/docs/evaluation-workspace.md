# Workspace-supplied self-check

When a separate workspace supplies `selfcheck.ps1`, invoke its current-final-product check from that workspace:

~~~powershell
& 'C:/absolute/path/to/workspace/selfcheck.ps1'
~~~

It rebuilds and checks using that workspace's Runner, replay and GPU defaults and its 30-second deadline. Timeout fails; `selfcheck.json` includes product SHA256, Build time and case stage times. A standalone generated game has no universal replay checker: use its own documented `--self-test` or the bounded launcher. Workspace self-checks remain advisory to the administrator's formal verdict.
