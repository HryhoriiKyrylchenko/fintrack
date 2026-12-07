# Security policy

FinTrack is a personal finance tracker that runs on your own machine. It keeps financial data, so
security problems matter even at this early stage.

## Supported versions

There are no releases yet. Only the current `main` branch is supported; fixes go there.

## Reporting a vulnerability

Please do **not** open a public issue, discussion or pull request for a security problem.

Report it privately through GitHub instead: on the repository's **Security** tab, choose
**Report a vulnerability**. Only the maintainer can see the report.

Please include:

- what the problem is and where it is (file, function, endpoint or screen);
- how to reproduce it, step by step;
- what an attacker could do with it.

Never include real financial data, credentials or connection strings in a report. Use invented
values, as the project's own tests do.

## What to expect

This is a project maintained by one person in their own time, so responses are best effort:

- an acknowledgement within about a week;
- an assessment, and a plan or a fix, as soon as possible after that;
- credit in the fix and in the published advisory, if you would like it.

Please give a reasonable amount of time for a fix before you disclose the problem publicly.

## Scope

In scope: the code in this repository (the Functions back end, the Blazor WebAssembly front end,
the scripts) and its configuration, including the GitHub workflows.

Out of scope: problems in third-party services the app calls (Frankfurter, CoinGecko) or in
dependencies, unless the way FinTrack uses them causes the problem. Dependency advisories are
tracked through Dependabot.
