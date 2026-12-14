# Contributing to Sinew

Thanks for helping. Sinew is a small language for data analysis and for drawing the results as charts and reports. It is written in C# on .NET 10.

## Before you start
- For anything bigger than a typo, open an issue first so we can agree on the approach.
- The language design lives in the reference docs at https://barpos.github.io/Sinew/. Changes to syntax or semantics need a discussion first.
- `PLANNED.md` lists features that could be added, each with a number and a priority. When your PR builds one, cross out its row and add the PR number. Never delete a row.

## Setup
1. Install the .NET 10 SDK, version 10.0.405 or later (set in `global.json`).
2. `git clone https://github.com/BarPos/Sinew && cd Sinew`
3. `dotnet build` and then `dotnet test`

## Tests
- Unit tests live in `tests/unit`.
- Golden tests live in `tests/golden/cases`. Each `.snw` program has an `.out` file with its expected output.
- Every ```sinew block in `docs/` runs as a test, so keep the examples working.
- New behaviour needs a test, and a bug fix needs a test that failed before the fix.

## Pull requests
- Keep each PR to one change, and branch from `main`.
- CI must pass on Windows, macOS and Linux, including the Native AOT build.
- You don't need to sign your commits.
- Write docs, messages and comments in plain English.
- Don't add new dependencies without asking first. `sinew` ships as a single native file.

## Packages
To publish a package to the registry, open a PR on https://github.com/BarPos/SinewPackages. To publish one from your own GitHub repository instead, start from the template at https://github.com/BarPos/SinewCustomPackage.

## License
By contributing, you agree that your work is released under the project's license (see LICENSE).
