**English** · [Español](README.es.md)

![WORL-D · One manuscript. An entire world.](docs/readme/cover-en.svg)

**WORL-D is a free, open-source Windows app for writing novels and series.** Write offline, open two books side by side and keep the characters, places and events they share within reach of your manuscript.

**[Download WORL-D 1.3.9 for Windows x64 ↓](https://github.com/salvadorrenovell/WORL-D/raw/main/downloads/WORL-D_1.3.9_Windows_x64.zip)** · [English guide](manuals/WORL-D_en.pdf) · [What's new](NOVEDADES-CHANGES.txt)

[![La primera ciudad in the manuscript editor with a chapter outline on the left, two volumes across the top and the inspector on the right](docs/readme/manuscript.png)](docs/readme/manuscript.png)

*El archipiélago · WORL-D 1.3.9 test screenshot in Spanish. Click to enlarge. New projects start blank.*

## Install or update

You'll need **Windows x64 and .NET Framework 4.8**. The ZIP includes the compiled app, user guides and source code.

1. If you already use WORL-D, back up your projects and close the app.
2. Download the [Windows ZIP](https://github.com/salvadorrenovell/WORL-D/raw/main/downloads/WORL-D_1.3.9_Windows_x64.zip) and choose **Extract All** into a new folder. GitHub's green Code button downloads the entire repository.
3. Run `WORL-D-Instalar.exe`, choose your language and check the target version. The wizard detects existing installations in the default location for your Windows account and offers to install, update or reinstall.
4. Launch WORL-D from Start. In **Library**, choose **New novel** or **New series** and save your `.world` file.

> [!IMPORTANT]
> The installer has no public code signature. Use the [ZIP SHA-256 checksum](downloads/WORL-D_1.3.9_SHA256.txt) to check download integrity. The tested executable retains the internal identifier `1.3.9-preview.10`. Run `Comprobar_version.cmd` to check whether the installed executable matches this package.

## Why did the lighthouse go dark?

In book one, Elena watches the lighthouse go dark at midnight. In book two, a witness insists it was already dark at eleven. Is that a clue or a continuity error? Here's how to trace it through the series.

1. **Find the scene.** Press **Ctrl+J** and combine words from the volume, act, chapter title or synopsis. Read the excerpt before jumping. If you remember the exact line, search the full novel instead.
2. **Compare the accounts.** Open the other volume in a second window. Each book has its own manuscript. A series shares entries, types and events across volumes in a single `.world` file.
3. **Record the evidence.** Create an entry for the lighthouse and link it to Elena and the witness. In **Types**, design a witness statement with fields for the source, reported time and degree of certainty.
4. **Lay out the clues.** Move cards on the **Board**, color the connections and save the view. In **Timeline**, record the events and specify which must happen first. Continuity checks use the facts and rules you enter. You decide whether the witness is lying.

## From first draft to finished book

| Task | Tools |
| --- | --- |
| Write | Work on paginated text with rulers, styles, tables, illustrations and footnotes. Keep the synopsis and word goal visible in the inspector. |
| Work by scene | Open **Story Studio** with **Ctrl+Shift+T**. Compare scenes in tabs and consult sources alongside the text. |
| Revise | Check spelling with **F7**, leave comments, compare versions and review tracked changes imported from Word. |
| Bring an existing draft | Import Markdown or DOCX. For Scrivener, keep the full project folder and select its `.scrivx` file in Story Studio. |
| Design the book | Choose chapters, paper size, inside margins, headers, footers and numbering. Check the cover and table of contents before exporting. |

**Export formats** · Use DOCX for editorial collaboration, vector PDF for fixed layouts, EPUB for reflowable ebooks and FDX for Final Draft scripts. The Kindle option produces an EPUB.

**Tip** · Press **Ctrl+K** to find a command and **Ctrl+F1** to collapse the ribbon. Use **Ctrl+Shift+S** to save a separate copy. Back up external reference materials alongside your projects.

## User guides in eight languages

[Español](manuals/WORL-D_es.pdf) · [English](manuals/WORL-D_en.pdf) · [Français](manuals/WORL-D_fr.pdf) · [Italiano](manuals/WORL-D_it.pdf) · [हिन्दी](manuals/WORL-D_hi.pdf) · [日本語](manuals/WORL-D_ja.pdf) · [简体中文](manuals/WORL-D_zh-Hans.pdf) · [繁體中文](manuals/WORL-D_zh-Hant.pdf)

The ZIP includes these guides in the `manuals` folder. See the [quick start](QUICKSTART-EN.md) or the extended manuals in [English](WORL-D_User_Manual_EN.pdf) and [Spanish](WORL-D_Manual_de_uso.pdf).

## Community and development

[Report an issue](https://github.com/salvadorrenovell/WORL-D/issues/new) · [Source](fuente/src) · [Tests](fuente/tests) · [Build guide](BUILD-EN.md) · [Compilación en español](COMPILAR.txt)

When reporting a problem, include your Windows version, display scaling, steps to reproduce it and the result you expected. Use fictional sample text and remove personal information from screenshots.

WORL-D has been distributed under [GPL-3.0-only](LICENSE) since version 1.2.0. Earlier releases published under MIT retain their [original terms](NOTICE-MIT.txt).
