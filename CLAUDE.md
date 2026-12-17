# DCAutomate - working agreements

Native C# Revit add-in: pyMEP (github.com/fadil-karim/pyMEP, a pyRevit
extension) rebuilt so it installs without pyRevit. Same ribbon, same tools,
same dialogs and messages, same settings and project data.

DCAutomate is the short name - the ribbon tab, the files, the code. The long
name, and the repository's, is Digital Construction Automation. The product
was called DCForge up to v1.2 and DCAccelerate in v1.3; see "The names
before this one".

- `docs/PORTING.md` is the rulebook for the code: which pyMEP module became
  which class, how Python idioms are written here, what must stay
  byte-identical. Read it before porting or changing a tool.
- pyMEP is the reference. A tool behaves the way its pyMEP script does;
  a deliberate difference is written down in `docs/PORTING.md`.
- pyMEP's own bugs are not fixed silently. The ones the owner had fixed
  here are in `docs/PORTING.md` section 13.3 and stay fixed when their
  script is ported again; a newly found one is reproduced and listed there
  until the owner decides.
- Data identifiers never change, whatever the product is called: the
  settings file (`%APPDATA%\pyRevit\pyMEP_settings.json`), the exports
  folder, shared-parameter, schema, family and type names stay pyMEP's, so
  both tools work on the same models. Only what the user reads says DCAutomate
  (`Brand.Text`). The one settings key that is the product's own,
  `dcautomate_github_repo`, still reads a value saved under one of its
  former names.
- No runtime NuGet dependencies, and nothing copied from pyRevit (GPL):
  DCAutomate is MIT.

## Build and test

```
tools/check.sh                # every Revit year (2022-2027) + unit tests
tools/check.sh 2025           # one year + unit tests
NO_TESTS=1 tools/check.sh     # builds only
```

Each year builds four things: the add-in, the loader and one hand-over for
each former name (copies installed as DCAccelerate, copies installed as
DCForge).

Needs the .NET SDK 8 and 10; Revit is not needed (NuGet reference packages).
`tools/check.sh` must be green before anything is pushed. New `.cs` and
`.xaml` files are picked up by globbing - no project file edits.

Nobody can run Revit on the build machines: say plainly in the reply what
was verified by build and tests and what still needs a look in Revit.

## Git

- Identity first, in every fresh checkout:
  `git config user.name "Fid" && git config user.email "fid_kk@proton.me"`,
  then check `git log -1 --format='%an <%ae>'` after the first commit and
  before pushing.
- Commit messages: imperative first line saying what the change does, blank
  line, short prose body (dash bullets are fine). One commit per coherent
  piece of work.
- No model names, AI attribution, co-author trailers, session links or other
  tooling identifiers - not in commits, titles, release text, code or
  comments.
- No pull requests unless asked.

## Release flow

- Every push to `main` is a release. Develop on the working branch, verify,
  then fast-forward `main` onto it and push - standing permission covers
  that push once the work is complete and verified.
- Versions are a counter: `v1.0`, `v1.1` ... `v1.9`, `v1.10`. Before the push
  to `main`, set `version.txt` to the next one (see the ledger below) -
  one version per push, however many commits it carries. The assembly
  name, the ribbon's panel title and the installer all read `version.txt`.
- Append the release's line to the ledger below in the same push.
- Write the release text into `release.txt` in the same push, and give it in
  the reply, in exactly this shape:

  ```
  Tag: v<next>  —  Title: <five to nine words, plain and evocative>
  Description: <one to three sentences of editorial prose: what changed for
  the person using it. No bullet lists, no jargon, no file names.>
  ```

  In `release.txt` the description may be wrapped; it is published as one
  paragraph. `tools/check.sh` fails while the tag in it is not the version
  in `version.txt`.
- The push to `main` publishes itself. When its `build` run has passed, the
  run's `publish` job creates the GitHub release: the tag on that commit,
  title and description from `release.txt`, and the four files that run
  built and tried out - `DCAutomate-Setup.exe`, `DCAutomate.zip`,
  `DCAccelerate.zip` and `DCForge.zip` (the package twice more; see "The
  names before this one"). Wait for the run, then say in the reply that the
  release is out with its four files - or what went wrong. On the working
  branch the `rehearse` job goes through the same steps without publishing;
  read its log before moving `main`.
- **Never push tags and never create releases yourself** (git, API or CLI):
  the dev environment refuses both, which is why the workflow does it. If
  the `publish` job fails, run the failed job again. If that does not help,
  the owner can publish by hand from the text in the reply: the `release`
  workflow then builds the files from the tag and attaches them. It
  refuses a tag that disagrees with `version.txt` at that commit.
- `DCAutomate > Install Update` installs the newest release that carries
  `DCAutomate.zip`, so `version.txt`, the tag and the file names are what make
  self-update work. Do not rename the files.

## The loader stays as it is

Revit's manifest names `DCAutomate.Loader.dll`, which starts the version named
in `%APPDATA%\DCAutomate\current.txt` (see `installer/README.md`). Revit asks
"load this add-in?" again whenever that DLL changes, so do not touch
`src/DCAutomate.Loader/` unless there is no other way. If it must change, raise
`LoaderVersion` in its project file and update the pinned hash in
`tests/DCAutomate.Tests/LoaderTests.cs`; the test that guards this fails until
both are done.

What every future build has to keep, because the installed loaders look for
it: a version folder holds `bin\R<year>\DCAutomate.<version>.dll` (the name goes
on with a digit after `DCAutomate.`; a DLL shipped beside it must not), and
that assembly has the class `DCAutomate.Framework.App`.

## The names before this one

The product was called DCForge up to v1.2 and DCAccelerate in v1.3
(`Brand.FormerNames`); the repository was called DCForge at first. Copies
installed under either name are still out there, and two things per name in
every release exist only for them:

- `bin\R<year>\DCForge.<version>.dll` and
  `bin\R<year>\DCAccelerate.<version>.dll` beside the add-in in every
  package: `src/DCAutomate.Handover`, built once per name - a few lines with
  the class `<name>.Framework.App` that start the DCAutomate build next to
  it. That name's loader starts nothing else, and its Install Update looks
  for it.
- `DCForge.zip` and `DCAccelerate.zip` on every release: `DCAutomate.zip`
  again, byte for byte. That name's Install Update only sees a release that
  carries its file.

A copy that came across through its own Install Update runs DCAutomate out
of the folder it was installed in (`%APPDATA%\DCForge`,
`%APPDATA%\DCAccelerate`) and goes on updating itself there
(`Updater.RunningFrom`). `DCAutomate-Setup.exe` moves it to DCAutomate's own
folders and removes the former names; all the setups share one application
id.

A copy installed as DCForge that took v1.3 on the way is still in
`%APPDATA%\DCForge` and needs both names: DCForge's loader starts it, and
v1.3's Install Update, which does the installing, looks for
`DCAccelerate.zip` and hands the session to `DCAccelerate.<version>.dll`.

The old spellings that are left in the code are there on purpose - in
`Brand.Former*`, `Config.FORMER_GITHUB_REPO_KEYS`, the hand-over project,
the installer, the release scripts and the tests of all this
(`tests/DCAutomate.Tests/FormerNameTests.cs`). Do not finish the rename
there. `tests/DCAutomate.Tests/Former/` holds the loader code of DCForge
v1.2 and of DCAccelerate v1.3, kept byte for byte so the tests can ask each
what it would start; a test pins their hashes.

Dropping a name is the owner's decision, not a clean-up. Without its zip a
copy still running a version of that name never hears of a new one; without
its hand-over a copy living in that name's folder refuses the update and
asks for the setup to be run. When one goes, it goes from
`Brand.FormerNames`, and the tests then say where else it is listed.

The build server tries the ways across on every push
(`installer/trial.ps1 -FormerSetup`, three runs): it fetches
`DCForge-Setup.exe` from the v1.2 release and `DCAccelerate-Setup.exe` from
the v1.3 release, installs one, lets that copy's own updater and loader
take the new package - the DCForge copy once more by way of the v1.3
package (`-Via`) - and runs the DCAutomate setup over it. The v1.2 and v1.3
releases therefore have to stay where they are, files included.

The repository's address is built in (`Brand.DefaultGitHubRepo`). When it
does not answer, the updater asks under the first one
(`Brand.FormerGitHubRepo`), which GitHub keeps redirecting to wherever the
repository lives now. So renaming the repository breaks nothing; in the
next release bring the constant up to date and add the address it replaces
to `Brand.FormerGitHubRepos`, so that a setting which saved the old one
reads as the built-in one.

GitHub only redirects while the old name stays free. A new repository called
`DCForge` in the same account would end that, and every copy installed as
DCForge - that address is all it knows - would stop finding updates. v1.3
asks under `Accelerated-Digital-Construction` first, so a repository of
that name in the account would mislead it the same way. Neither name is to
be used again.

## Prompt archive

`prompt text/` holds the records for the version currently in service -
nothing else. Shipping version N replaces the folder's contents wholesale,
in the same push that releases the version: remove the previous version's
folder(s) and add `prompt text/N/` containing `input.txt` (the prompt, byte
for byte), `output.txt` (the reply that shipped it, byte for byte),
`ai model.txt` (three lines: Anthropic / Claude / Fable 5 Max unless the
owner directs otherwise) and every input image and file the owner provided,
each under its own name. The files are owner-supplied records: never edit,
reformat, trim or regenerate them.

N counts shipped prompts, not releases: a push that ships no new prompt
leaves the folder as it is.

## Release ledger

One line per push to `main`, newest last: tag, prompt number, title.

- v1.0 - prompt 1 - The whole pyMEP toolkit, no pyRevit required
- v1.1 - prompt 2 - Twenty-six pyMEP bugs put right
- v1.2 - prompt 3 - New versions now publish themselves
- v1.3 - prompt 4 - DCForge becomes DCAccelerate and carries itself over
- v1.4 - prompt 5 - DCAutomate takes over from DCAccelerate and DCForge
