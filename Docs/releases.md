# Releasing Pixel Vision 8

The inherited `v1.3.0` tag is the starting point. Keep the repository token read-only by default. Under **Settings → Actions → General → Workflow permissions**, allow GitHub Actions to create and approve pull requests. Release Please creates PRs; it does not approve them.

1. Squash changes into `master` using a Conventional Commit subject. `fix:` increments the patch, `feat:` the minor, and `feat!:` the major. Use `chore:` for maintenance that should not trigger a release.
2. Release Please maintains a single release PR with `CHANGELOG.md`, `version.txt` and `.release-please-manifest.json`. Review the notes, especially older commits without a conventional subject. For the first release, include the export pipeline (#43) and sprite fixes (#44) in the draft notes if missing.
3. Check the release PR before merging. If bot-created PRs do not start CI, run **Build smoke tests** manually on the release branch. Merge only after verification.
4. The merge creates a draft GitHub release and packages its exact commit. Check the version and all three ZIPs before publishing. For preview builds select **Set as a pre-release** in GitHub. Publish before merging another release PR.

If packaging fails, leave the draft unpublished and rerun the failed jobs on the original run. Running Release Please again is not a packaging retry. After fixing permissions, rerun the failed Release Please job or let the next push to `master` reconcile the release PR.
