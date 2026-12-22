# Contributor's Guide

Here are a couple of things to make your experience in the community more enjoyable. 

### Before you start coding, please submit the Feature Design

The code of Yafc is complicated enough that we want to make it simpler. In other words, if your feature increases the complexity, then please make a Feature Design issue with your proposal before coding, so we can discuss if this feature can be added to Yafc.

### Setting up environment
* Please inspect and run [set-up-git-hooks.sh](/set-up-git-hooks.sh) once. It sets up a check that runs `dotnet format --verify-no-changes --severity info` before every `git push`, and stops the push if the code does not follow the rules in [.editorconfig](/.editorconfig). Fix the reported problems in your IDE, or run the command without `--verify-no-changes` to apply all fixes at once. Check the result before you commit it, because a fix can change how the code behaves. The CI runs the same check for every pull request.

### Coding
* For the conventions that we use, please refer to the [Code Style](/Docs/CodeStyle.md).
* In Visual Studio, you can check some of the rules by running Code Cleanup, or Format Document with "Ctrl+K, Ctrl+D".

### Pull Request
* Please provide a short description of your change in the [changelog](https://github.com/Yafc-CE/yafc-ce/blob/master/changelog.txt).
* In the PR, please provide a short description of the issue, and how your PR solves that issue.
* If you need to update the branch to resolve conflicts with the master branch, then please do it by rebasing your branch, not by a merge commit.
* If you make a fix to the issue during the PR review, then please push a separate commit that fixes the issue, without rebasing the branch at the same time. That helps with the review as we need to review only the fix instead of the whole branch again. The easiest way is a fixup commit: `git commit --fixup=<sha of the commit you fix>`. Please keep the fixup commits until the reviewer is happy with the changes, then squash them into the commits they fix with `git rebase -i --autosquash master`.
