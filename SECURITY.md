# Security policy

## Supported versions
Only the latest release gets security fixes. Run `sinew update` to get it.

## Reporting a problem
Please don't open a public issue. Report it privately through
GitHub: **Security → Report a vulnerability** on this repository.

Include the Sinew version (`sinew --version`), your OS, and steps or a
program that shows the problem.

You can expect a first reply within 7 days. Once a fix is released, the
problem is disclosed in a GitHub advisory, with credit to you if you want it.

## Scope
In scope: the `sinew` binary, the install scripts, `sinew update`, the
package client and lockfile checks, the plugin process protocol, and the NuGet packages.
Packages in SinewPackages are written by their authors: report a problem in one there.
