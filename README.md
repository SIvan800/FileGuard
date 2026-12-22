# FileGuard-File Integrity Monitoring System
FileGuard is a C#-based file integrity monitoring system that detects suspicious file modifications and potential ransomware activity. It combines hashing, entropy analysis, real-time file monitoring, a global Sliding Window, and Canary Files to assess risk and provide alerts of suspicious behavior for users


## The risk score
FileGuard weighs five types of evidence into one risk score from 0 to 100: the rate of file changes, an entropy increase, a suspicious suffix, a ransom-note-like file name and a change to a canary file. Each type can add up to its **weight**, a percentage; the five weights add up to exactly 100 (FileGuard will not start otherwise). The default is 20 for each type. Each type earns its whole weight as soon as it appears, even on a single file. Optionally (`EntropyIncreaseFilesForFullWeight`, `SuspiciousSuffixFilesForFullWeight`) entropy and suffix can be made to earn their share gradually, with the number of *different* files affected (a file that was encrypted and then renamed counts once). The score is calculated over a recent window (5 minutes by default). The user is alerted when it reaches a threshold: Info from 15, Warning from 35 and Critical from 60. Alerts are shown on the console and appended, with the complete list of files, to `alerts.jsonl` in the baseline directory. An alert says "suspicious file activity"; it never claims that ransomware was found.

### Choosing the weights
Every directory behaves differently, so the weights and thresholds are settings (`Risk` in `appsettings.json`, printed at every start). Examples of how to choose them:
- A directory of photos, videos or archives holds files that are already close to the maximum entropy, so an entropy increase says little: lower `EntropyIncrease` and raise `Canary` and `SuspiciousSuffix`.
- A directory of source code or build output changes in bursts all day, so `ChangeRate` says little: lower it.
- A directory of documents that are rarely touched suits a high `EntropyIncrease` and a high `Canary`.
- A weight of 0 switches that type of evidence off; give its share to the others so the total stays 100.

The numbers are FileGuard's own starting point, not values taken from research. One setting applies to all monitored directories of an installation.

## Protecting the baseline
`baseline.json` is what every later change is compared with. FileGuard cannot protect it from someone who can write to it, for example malware running as the same user: it could delete the baseline, attack, and put another baseline in its place, and FileGuard would not notice. So:
- **Copy `baseline.json` to a safe place as soon as it is created** (FileGuard says so on the console): a removable drive, another computer or read-only storage. A copy on the same disk can be deleted too.
- If something looks wrong, stop FileGuard, put the safe copy back in place of `baseline.json` and start FileGuard again. The scan at startup reports every difference between the files now and the safe baseline.
- A safe copy gets older as you work. After large changes you made yourself, run FileGuard with `--rebaseline` and keep a new copy.

## Known limits
- The baseline and `alerts.jsonl` can be edited or deleted by whoever has the user's rights, and the settings in `appsettings.json` can be read by them.
- FileGuard watches files, not processes, so it cannot say which program made a change.
- Evidence expires after the window, so a very slow attack may never add up to an alert.
- By default the score does not grow with the number of files: one file with an entropy increase earns the same points as a thousand. A single harmless file (for example a compressed save) can therefore raise an Info alert.

## Testing with the simulator
`src/FileGuard.Simulator` is a separate tool that acts out ransomware-like behaviour (fast rewriting, full or partial "encryption", slow encryption, renaming) and ordinary
user activity on generated text, Word, PDF and JPEG files in a sandbox directory, to test FileGuard's detection and alerts. See [its README](src/FileGuard.Simulator/README.md).
