# GitVisualizer

GitVisualizer shows what happens inside a Git repository while you work with Git in a terminal. It is made for people who are learning Git and for those who teach it.

![History with a branch, a moved branch and two unreachable commits](docs/history.png)

- **History:** commits, branches, tags and `HEAD` as a graph that is updated and animated after every command
- **Index and last commit:** which files are staged and what the next commit will contain
- **Unreachable commits:** what `reset`, `rebase` and `commit --amend` leave behind
- **Objects:** the trees and blobs in which Git stores your files
- **Explanations:** a short "What is this?" for every element, a legend and a glossary
- **Presentation mode:** large elements for a projector (F11)

GitVisualizer only reads. It never changes a repository, never runs Git and never connects to the internet. It does not show the working directory, so a new or changed file appears only after `git add`.

## Download

Archives for Windows, macOS and Linux are on the [releases page](https://github.com/s-wagner/GitVisualizer/releases). Unpack the whole archive into any folder and start the program. Neither .NET nor Git has to be installed.

| System | Archive | Requirement |
|---|---|---|
| Windows | `windows-x64.zip` or `windows-arm64.zip` | Windows 10 22H2 or later |
| macOS | `macos-arm64.zip` (Apple silicon) or `macos-x64.zip` (Intel) | macOS 14 or later |
| Linux | `linux-x64.tar.gz` | Ubuntu 22.04 or comparable, X11 or XWayland, fontconfig |

The program is not signed with a paid certificate. Therefore, the operating system warns you when you start it for the first time:

- **Windows:** If "Windows protected your PC" appears, choose "More info" and then "Run anyway".
- **macOS:** Open the program and close the message. Then open System Settings > Privacy & Security, scroll down and choose "Open Anyway". Alternatively, run `xattr -dr com.apple.quarantine GitVisualizer.app` in the folder of the program.

You can compare the checksum of the archive with `SHA256SUMS.txt` on the releases page.

Settings are stored in the folder `.gitvisualizer` in your home directory. To remove the program, delete this folder and the folder of the program.

## First steps

1. Start GitVisualizer and place it beside a terminal.
2. Create a repository with `git init my-repo` and open its folder in GitVisualizer.
3. Create a file, run `git add` and `git commit` and watch what happens after each command.
4. Click on anything you do not know. F1 opens the help with all keys.

![Two commits with their trees and blobs](docs/objects.png)

Switch on "Objects" (F9) to see how Git stores the files. Pin two commits to see which objects they share.

## Limits

- Very large repositories are not the target. The program is designed for about 1,000 commits and 1,000 files.
- A split index is not supported. Everything else in such a repository is still displayed.

## Development

The program is written in C# with .NET 10 and [Avalonia](https://avaloniaui.net). The [specification](SPECIFICATION.md) is in German.

```
dotnet run --project src/GitVisualizer.App
dotnet run --project tests/GitVisualizer.Tests
```

The tests need Git because they compare the results with it. These variables are optional:

| Variable | Meaning |
|---|---|
| `GITVISUALIZER_TEST_GIT` | Git executables to test with, separated like `PATH` |
| `GITVISUALIZER_TEST_PICTURES` | Existing folder for pictures of the window |

`packaging/pack.ps1 -Runtime win-x64` creates an archive in the folder `artifacts`. To publish a version, change `Version` in `Directory.Build.props`, commit it and push a tag with the same number, for example `v0.9.0`. The workflow then creates a draft of the release with all archives.

## License

[MIT](LICENSE). The archives also contain the licenses of the included libraries.
