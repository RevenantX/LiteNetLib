---
name: update-litenetlib-version
description: Update LiteNetLib to a requested version, regenerate documentation, update the Unity UPM branch, and build a NuGet package.
---

# Update the LiteNetLib version

Use this workflow when asked to update or release a LiteNetLib version. The user must provide the target version; do not guess it. Run commands from the repository root.

## Prepare

1. Check the current branch, worktree status, and local `upm` branch. Use the intended source branch for the release, normally `master`, not `upm`. If the source branch is unclear, ask the user.
2. Do not overwrite or include unrelated changes. If existing changes would interfere with generating docs, committing, or switching branches, stop and ask the user how to proceed. Do not stash, discard, or reset their changes.
3. Check that the target version is valid for both NuGet's `PackageVersion` and .NET's numeric `AssemblyVersion`. If it cannot be used for both, ask the user what assembly version to use.

## Update and commit the source branch

1. In `LiteNetLib/LiteNetLib.csproj`, set `PackageVersion` and `AssemblyVersion` to the target version (or the explicitly agreed assembly version).
2. Set `PackageReleaseNotes` to `https://github.com/RevenantX/LiteNetLib/releases/tag/{version}`, replacing `{version}` with the target package version. The release or tag does not need to exist yet.
3. Generate documentation with `./update_docs.sh` on Unix-like systems or `update_docs.bat` on Windows. The scripts invoke DocFX using `docfx_project/docfx.json` and generate the site in `docs/`. If DocFX is unavailable or generation fails, report the error and stop rather than committing incomplete output.
4. Review the project and generated documentation changes. Include the relevant generated files, including any new files, but exclude unrelated changes. Verify the version fields and release-notes URL.
5. Commit the release changes on the source branch with the subject `LiteNetLib version {version}`. Record the resulting commit ID.

## Update the UPM branch

1. Ensure the worktree is clean before switching branches. Switch to the existing `upm` branch and merge the recorded source release commit into it. If the branch is missing, the merge conflicts, or switching would affect unrelated work, stop and ask the user; do not force the merge or discard changes.
2. In `LiteNetLib/package.json` on `upm`, set only the `version` field to the target package version. Preserve the branch's other Unity package metadata. Do not update the source branch's package file as a substitute.
3. Verify that `upm` contains the source release commit, that the project and Unity package versions match the intended values, and that the JSON remains valid.
4. Commit the UPM package version update on `upm`, separately from the source release commit, using a descriptive message such as `package.json update version to {version}`.

## Return to master

Ensure the worktree is clean and switch back to `master`. If switching would affect unrelated changes, stop and ask the user instead of stashing or discarding them.

## Build the NuGet package

As the final step, build the project on `master` in Release mode and pack it using the same commands as the repository's NuGet workflow:

```sh
dotnet build LiteNetLib/LiteNetLib.csproj --configuration Release
dotnet pack LiteNetLib/LiteNetLib.csproj --configuration Release --no-build --output ./nupkgs
```

Verify that both commands succeed and that `nupkgs/` contains the package for the target version. Report the package path, both commit IDs, and the final branch. Report any build or packaging failure instead of claiming success.

Do not create a tag or GitHub release, publish packages, or push branches unless the user explicitly requests it.
