# Shell and tooling pitfalls

For every session and subagent, on any machine. Paths and tools of one machine are in `CLAUDE.local.md`, if it exists. The hook `.claude/hooks/bash-guard.mjs` blocks the worst of these; its message says what to do instead. It reads the whole command, so text that only mentions a blocked command (a heredoc, a commit message) is blocked too: write files with the Write tool.

- **Python:** never inline (`python -c`, `python -`, heredocs). Write a script file in the scratchpad and run it with `python -I`.
- **dotnet:**
  - Run every call from the repository root: elsewhere `global.json` does not apply and another SDK is picked.
  - Never build, test or run `run-local.ps1` while another build or test run is in progress (CS2012). Stop the app before a build.
  - `dotnet build -q` means `--question`; use `-v q`. One test project needs `--project`.
  - Count tests from the runner's "total:" line, never from a summary.
  - A new advisory turns restore into an error (NU1903) on every branch. Stop and tell the developer: it is fixed on its own branch first, never with `-p:NuGetAudit=false`.
- **Editing files:**
  - Use the Edit tool. A script that edits files checks that each replacement matches exactly once.
  - A loop with `$(...)` and nested quotes, or `pwsh -Command` with regexes and backticks, often fails to parse: put it in a script file.
  - A `sed` on a doc can hit the same phrase elsewhere: anchor it to a line, then check `git diff main -- <file>` for removed lines.
  - `[IO.File]::WriteAllText` writes UTF-8 without a BOM. Characters such as U+2212 or U+2192 typed into an edit arrive raw: compare counts with `git show main:<file>`.
- **PowerShell:**
  - `exit` inside `try` still runs `finally`. Read `$LASTEXITCODE` right after the native call. A `$null` passed to a `[string]` parameter becomes "".
  - Parse-check a script with `[System.Management.Automation.Language.Parser]::ParseFile`.
  - `Invoke-WebRequest` returns an `application/problem+json` body as bytes; decode it with `[Text.Encoding]::UTF8.GetString`. `ConvertFrom-Json` keeps `yyyy-MM-dd` as strings.
  - A problem's code is in `code`, its parameters in `params`.
- **Searching `src`:** restrict it to `*.cs`, `*.razor` and `*.resx`; otherwise `bin` and `obj` are searched too.
- **Long work** runs in the background with a generous time-out; wait for the notification, never poll its output.
- **Processes:** stop only those you started. Port 10000 may be the IDE's Azurite: reuse it, never stop it.
- SonarLint messages of the editor (`csharpsquid:*`) are not build warnings; the build and `scripts/dev/sonar-check.ps1` are the judges.
