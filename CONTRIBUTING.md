# Contributing

Open an issue for reproducible setup or compatibility problems. Include the Windows edition, CPU architecture, QZ Tray version and the step that failed. Remove customer details, printer serial numbers and personal file paths. Report sensitive issues through [private reporting](SECURITY.md).

For a change, fork the project, create a branch, run `./build.ps1` in Windows PowerShell and open a pull request. Include a regression test for behavior changes. The integration workflow is intended only for disposable GitHub-hosted Windows machines.

Keep the installer URL and hash for each architecture together. For a QZ upgrade, check the upstream release and verify both download digests. Preserve existing blocks and custom certificates. Never commit signing keys, credentials, executable dependencies or real print data. Changes to trusted identities, permissions, installation or release steps require maintainer review.
