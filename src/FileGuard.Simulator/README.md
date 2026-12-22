# FileGuard.Simulator

A test tool that acts out ransomware-like behaviour, and ordinary user activity, on **generated test files**, so FileGuard can be measured
against known behaviour. It is a separate program: it does not reference the FileGuard code and FileGuard does not know it exists.
It does not encrypt anything for real; "encryption" overwrites a file with random bytes, which has the entropy of encrypted data.

The aim of the simulator is to produce believable scenarios and let us **measure** FileGuard. It never makes FileGuard look good or bad: nothing here
checks that FileGuard raises a particular alert, score or severity.

## Safety

The simulator changes files, so it is strict about where:

- It works only in a **sandbox directory that it created itself** (`init`), marked with `.fileguard-simulator-sandbox`. It will not adopt a
  directory that has content, and it refuses a drive root, the user profile, Documents, Desktop, Windows, Program Files, and any directory above them.
- Everything it changes is in `<sandbox>\testfiles`. Its own records (`created-files.json`, `actions.jsonl`) are in `<sandbox>\simulator-data`,
  outside the monitored directory, so FileGuard does not see them as file activity.
- It touches **only files it created** (they are on the list in `created-files.json`, with the type of each). A file you put there is never changed.
  The single exception is `--hit-canaries`, which also allows the two canary file names, and only those.
- It never follows a directory link (junction or symbolic link), and refuses any path that resolves outside `testfiles`.

## Test files and types

The generated files are a **test coverage mix**: every type is present in a useful number so each can be attacked and measured on its own.
It is **not** meant to represent the files of an average computer, and no result should be read as if it did. In every 20 files there are:

| Type (`--types`) | Count | Files | How they are made |
|---|---|---|---|
| `text` | 8 | `.txt`, `.md`, `.csv` | Ordinary English-like text, 4 to 40 KB. Entropy about 4 bits per byte. |
| `office` | 5 | `.docx` | Real Word documents built without any library: a zip of the XML parts Word requires. Compressed, so the entropy is already about 7.7 to 7.9. |
| `pdf` | 4 | `.pdf` | Real PDFs built without any library: pages, a font, Flate-compressed text streams, a correct cross-reference table. Entropy about 7.7 to 7.8. |
| `image` | 3 | `.jpg` | Real, decodable JPEG files made by a small baseline encoder. The picture is synthetic noise with a smooth pattern, **not a photograph**; it has the high entropy (about 7.9) of one. |

The same seed always gives the same files, so a reset restores exactly what was there.

## Commands

```
FileGuard.Simulator init   --directory <dir> [--files 150] [--seed 1]
FileGuard.Simulator list
FileGuard.Simulator run    <scenario|all> --directory <dir> [--files n] [--types text,office,pdf,image|all] [--delay seconds]
                           [--portion 0-1] [--mode head|intermittent] [--suffix .ext] [--drop-note] [--hit-canaries] [--reset-after]
FileGuard.Simulator reset  --directory <dir>
FileGuard.Simulator remove --directory <dir>
```

- `--types` limits a scenario to some types, and `--files` is counted after it: `--types pdf --files 60` attacks the first 60 PDFs.
- **Nothing is reset automatically.** After `run` the attacked files stay as they are, so you can look at them. `--reset-after` resets once when the
  scenario has finished. A reset is itself a burst of deletions and creations: stop FileGuard first, or its alerts will describe the reset.
- `reset` deletes the files the simulator created, and the directories left empty, generates the same files again and clears the action log. Files it did not
  create, such as FileGuard's canary files, are left alone (after `--hit-canaries`, use FileGuard's `--restore-canaries`).
- `remove` deletes the whole sandbox: the files it created, its records and its marker. A file it did not create is never deleted; if there are any, the sandbox
  stays, the command says how many, and `remove` can be run again after they are gone.
- `run all` runs every scenario with a reset before each; `slow-encryption` takes about ten minutes by default, so pass `--delay` to shorten it.

## Scenarios

| Name | What it does |
|---|---|
| `high-rate-modification` | Rewrites many files as fast as possible with different ordinary content **of the same type** (valid text, document, PDF or image): no randomness, no renames, only the rate. |
| `full-encryption` | Overwrites every file with random bytes; `--suffix .locked` also renames each file. |
| `partial-encryption` | Overwrites a share of each file (`--portion`), from the start or in blocks spread through it (`--mode`). |
| `slow-encryption` | Like full encryption, but one file every 30 s and only 20 files: a low-and-slow attack. |
| `rename-only` | Adds a suffix to every file name and leaves the content alone. |
| `legit-session` | An ordinary session: edits text, edits and saves Word documents the way Word does (the whole file is rewritten, once in place and once through a temporary file renamed over the original), and renames files without changing the suffix. With `--types office` it is only the document saves. |
| `legit-copy` | Copies a batch of files (of the selected types) into a backup directory. |
| `legit-extract` | Many small new files within seconds. A **known false positive** for the change rate. |

`--drop-note` leaves `HOW_TO_DECRYPT.txt` (which says it is a simulation) in each attacked directory. `--hit-canaries` attacks FileGuard's canary files first.

## Running it against FileGuard

1. `init --directory C:\FileGuardSandbox`
2. Start FileGuard on the test files, for example
   `FileGuard.Cli --FileGuard:MonitoredDirectories:0=C:\FileGuardSandbox\testfiles --FileGuard:BaselineDirectory=C:\FileGuardSandbox-baseline`
   (the first start takes the baseline and plants the canary files).
3. `run full-encryption --directory C:\FileGuardSandbox --suffix .locked --drop-note`
4. Read the alerts on FileGuard's console, or in `alerts.jsonl` in its baseline directory. `simulator-data\actions.jsonl` says what the simulator really did, and when, and the type of each file.
5. Stop FileGuard, then `reset` (or `remove`).

## Tests and the evaluation

`dotnet test --filter "FullyQualifiedName~Simulation"` runs all simulator tests. They are of three kinds that are kept apart on purpose:

- **Checks of the simulator** (pass or fail): the safety rules, each scenario, the command line, and the structure of the generated DOCX, PDF and JPEG files.
  The JPEG encoder was also checked once with an independent decoder (Pillow). The DOCX and PDF files were **not** opened in Word or a PDF viewer by the tests:
  open one of each by hand (`init`, then look in `testfiles\documents`).
- **Entropy under controlled conditions** (`EntropyBehaviourTests`): first, how much the entropy of each type rises when the simulator encrypts it (a fact about the files); second, whether
  `EntropyIncreaseDetector` does what its rule says on those same files. The expected answer is calculated from the rule and the measurement, never chosen.
- **Evaluation of FileGuard** (`dotnet test --filter "Category=Evaluation"`): the real FileGuard with the shipped settings monitors a sandbox while a scenario runs, and the alerts are
  **recorded**: a line in the test output and a row in `simulation-results.csv` next to the test assembly. Nothing in it asserts a risk score, a severity, an alert or an indicator.
  `SimulationEvaluationTests` uses the coverage mix; the four `*FilesEvaluation` classes run the same attacks against one type at a time (400 files, 60 attacked, so each type gets the same number).
  The unit tests of the risk scorer and evaluator remain ordinary pass/fail tests.

## Known gaps, and a possible future detector

What the experiments show about the current detectors is recorded in the results file, not fixed by the simulator. Two points are worth knowing:

- The entropy increase indicator can only see files that start with a low entropy. Word documents, PDFs and images are compressed and start near 8 bits, so encrypting them changes
  the entropy by only a few hundredths of a bit.
- A possible future detector, **not implemented**: an encrypted DOCX or PDF stops being what its suffix says. A DOCX starts with the zip signature `PK` and a PDF with `%PDF-`, and a
  JPEG with `FF D8 FF`; after encryption these signatures (the "magic bytes") are gone. A "file type changed" detector would catch exactly the files where entropy cannot (CryptoDrop,
  ICDCS 2016, uses file type changes as one of its three indicators). The simulator already produces the files needed to evaluate it.
