# Releasing

Releases are built by the [Build workflow](../.github/workflows/build.yml) on GitHub-hosted runners,
signed through the [SignPath Foundation](https://signpath.org/) program and attached to a draft release.
Nothing is built or signed on a developer machine.

## Making a release

1. Set `<Version>` in `src/OpenSoundcore/OpenSoundcore.csproj` (for example `1.2.3`), commit and push to `main`.
2. Tag the commit and push the tag. The tag must be `v` + the version, or the workflow stops:

   ```powershell
   git tag -a v1.2.3 -m "OpenSoundcore 1.2.3"
   git push origin v1.2.3
   ```

3. The workflow builds the exe and sends a signing request to SignPath. An approver gets an email and
   approves it in SignPath. The workflow waits up to an hour for that.
4. The workflow checks the signature, records a [build provenance attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations)
   and creates a **draft** release with the signed exe and its SHA-256.
5. Write the release notes on GitHub and publish the draft.

If SignPath isn't configured yet (see below), step 3 is skipped: the release gets the unsigned exe
and the workflow shows a warning.

Anyone can check that a downloaded exe was built by this workflow from this repository:

```powershell
gh attestation verify OpenSoundcore.exe --repo 98rambo/OpenSoundcore
```

## One-time SignPath setup

After the project is accepted into the SignPath Foundation program:

1. In SignPath, add the predefined trusted build system **GitHub.com** to the organization and link it
   to the OpenSoundcore project.
2. Add an artifact configuration with the contents of [`.signpath/artifact-configuration.xml`](../.signpath/artifact-configuration.xml)
   and make it the default. It only allows signing `OpenSoundcore.exe` whose product name is
   `OpenSoundcore` and whose product version matches the released version.
3. Create a signing policy (for example `release-signing`) that uses the SignPath Foundation certificate
   and requires manual approval.
4. Create a CI user with the *Submitter* role on that policy and generate an API token for it.
5. In GitHub, open **Settings → Secrets and variables → Actions** and add:
   - secret `SIGNPATH_API_TOKEN`: the CI user's API token;
   - variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`.

From the next tag on, releases are signed. Everyone on the team needs two-factor authentication on
both GitHub and SignPath.
