# What the next version brings

One file per pull request, instead of a line in [`CHANGELOG.md`](../CHANGELOG.md): two pull requests never write in the same file, so nothing is doubled or lost when they merge.

- **A pull request people will notice adds `changelog/<topic>.md`** (small letters, digits and hyphens: `mini-player-bounce.md`), with its entries as they will read in the changelog, each on one line, in English:

  ```markdown
  - **A bouncier mini player (Windows, Mac)**: it used to dart to the edge of the window and stop dead. It now slides out and back with a small, soft bounce.
  ```

- **It never touches `CHANGELOG.md`.** Tests, docs or tools alone need no file.
- **It changes something not released yet?** Correct the file that tells of it instead of adding another.

`node tools/changelog.mjs` shows what the next version has so far, `node tools/changelog.mjs check` what is wrong. On the branch that prepares a version, `node tools/changelog.mjs release <x.y.z>` puts everything under that version in `CHANGELOG.md` and empties this folder.
