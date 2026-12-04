# MT3CardTools

Tools for working with Maximum Tune 3 cards.

## Features
- Card data editing (v337, v363, v386 cards, EXP and JPN)
- Card file converter between `.bin`, split-track and `.RAW` dumps (see below)
- Card region swapping
- Card generation
- Card ID renewal (de-links a card from data saved on a machine)
- Card read/write using the original card reader/writer
- Safe saving: writes through a temp file and keeps a `.bak` of the previous file (setting `CardEditor_BackupOnSave`)
- Before overwriting a physical card, the current contents are dumped to a `Backups` folder (best effort)

Cards of versions v307 and v322 are recognised but have no editor.

## Card file formats
| Format | Files | Open | Save / convert to |
|---|---|---|---|
| Single card file (default) | `card.bin`, 207 bytes | yes | yes |
| Split tracks | `card.track_0`, `card.track_1`, `card.track_2`, 69 bytes each | yes | yes |
| Text `.RAW` dump | `card.RAW` with `[SETUP]` and `[DATA]` sections, as found in some game dumps | yes (converted to `.bin`) | no |

- `.bin` is listed first in every file dialog. You can switch back to split tracks in the editor options.
- Opening a `.RAW` converts it to a `.bin` next to it and opens that. The `.RAW` is never modified and an existing
  `.bin` is never overwritten (a numbered name is used when the contents differ).
- **Tools -> Card file converter** copies the card bytes between these formats. It needs no encryption keys, does not
  re-encrypt anything and checks the card checksum, so the card stays bit-for-bit identical.
- A `.RAW` is only accepted when the decoded card passes its checksum, so a dump in an unknown layout is rejected
  instead of producing garbage.

## Setup
1. Build with Visual Studio 2019+ or `msbuild MT3CardTools.sln /p:Configuration=Release` (.NET Framework 4.7.2, Windows only).
2. Start the program and open **Tools -> Encryption key extractor**. Point it at your own copy of the game data file so the card keys can be read. No keys are shipped with this repository.

## Command line
```
MT3CardTools [-log] [-reader] [-generator] [-keyextract] [card files...]
MT3CardTools -fix  <card> <output>     re-sign a card (recomputes MAC and checksum)
MT3CardTools -diff <cardA> <cardB>     list decoded fields that differ (exit code 4 if different)
```

## Tests
`dotnet test MT3CardTools.Tests` runs the unit tests (CRC, DES, MAC, card round trip). They use random throw-away keys, not real ones.

Special thanks:
  - PockyWitch - SHA1 MAC reverse engineering

<a rel="license" href="http://creativecommons.org/licenses/by-nc-sa/4.0/"><img alt="Creative Commons License" style="border-width:0" src="https://i.creativecommons.org/l/by-nc-sa/4.0/88x31.png" /></a><br />This work is licensed under a <a rel="license" href="http://creativecommons.org/licenses/by-nc-sa/4.0/">Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International License</a>.
