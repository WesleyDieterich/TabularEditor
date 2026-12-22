# AGENTS.md

Guidance for AI coding agents working in this repository.

## Project Overview

This repository (`WesleyDieterich/TabularEditorNext`) is an independent fork of **Tabular Editor 2** for editing Power BI and Analysis Services tabular models. It is a **Windows Forms (.NET Framework 4.8)** desktop application written in C#.

Compared to upstream Tabular Editor 2, this fork adds a modern tabbed workspace with light/dark theming, tabbed **Expression Editor** and **DAX Query** editors, **Explore Data** table previews with filtering and Excel export, a **Pivot Table** builder, a **Model Diagram** view, **Refresh Data / Refresh History**, **Filter Dump Measure** generation, customizable workspace tabs, and inline hex color previews/picker in DAX.

## Solution & Directory Structure

Main solution: `TabularEditor.sln`

| Project / Path | Purpose |
| --- | --- |
| `TabularEditor/` | Main WinForms application (`TabularEditor.exe`, .NET Framework 4.8, C# 10). |
| `TabularEditor/FormMain.cs` | Main window shell, workspace tabs, menus, keyboard shortcuts, and window placement. |
| `TabularEditor/UI/` | Core UI controllers (`UIController*.cs`), theming (`AppTheme.cs`), workspace tabs (`WorkspaceTabManager.cs`), DAX queries (`DaxQueryTabs.cs`, `DaxQueryEditor.cs`), `PivotView.cs`, `RefreshHistory.cs`, `FilterDump.cs`, ScintillaNET code editor (`ScintillaCodeEditor.cs`, `EditorFindReplaceDialog.cs`, `EditorCompletionPopup.cs`, `EditorColorPicker.cs`, `EditorWordWrap.cs`). |
| `TabularEditor/UI/ModelDiagram/` | Interactive model diagram (`DiagramView.cs`, `DiagramCanvas.cs`, `DiagramLayoutStore.cs`, `RelationshipDialog.cs`, `RelationshipEdits.cs`, `AutoLayout.cs`). |
| `TabularEditor/UI/Dialogs/` | Modal dialogs and wizards (Connect, Preferences, Import Tables, Deployment, etc.). |
| `TabularEditor/UIServices/` | Persistence (`Preferences.cs`), `Policies.cs`, `UpdateService.cs`, `DaxFormatter.cs`, `PowerBIHelper.cs`, etc. |
| `TabularEditor/TextServices/` | Lexers, parsers, DAX caret context, function catalog, and `ColorLiterals.cs`. |
| `TabularEditor/BestPracticeAnalyzer/` | Best Practice Analyzer UI and rule engine. |
| `TabularEditor/Scripting/` | C# scripting engine (`ScriptEngine.cs`, `ScriptApi.cs`, `ScriptHelper.cs`). |
| `TOMWrapper/` | Abstraction layer over Microsoft Analysis Services TOM (`TOMWrapper.dll`), including undo/redo (`UndoFramework/`), serialization (BIM/folder/TMDL), and model wrappers. |
| `AntlrGrammars/` | ANTLR grammar project (`CSharpGrammar.dll`) used by `TOMWrapper`. |
| `TabularEditorTest/` | MSTest unit tests for `TabularEditor` (`InternalsVisibleTo("TabularEditorTest")` is enabled). |
| `TOMWrapperTest/` | Unit/regression tests for `TOMWrapper`. |
| `TabularEditorInstaller/` | Visual Studio Installer project (`.vdproj`) for MSI packaging. |
| `BPALib.sln` / `BPALib.csproj` | Standalone Best Practice Analyzer library build. |
| `build-release.ps1` | Full release pipeline (MSBuild, signing, MSI via `devenv.com`, portable ZIP, SHA-256 release notes). |
| `SharedAssemblyInfo.cs` | Shared assembly version and `AssemblyInformationalVersion` (currently `1.2.0`). |

## Build & Test

This is a **.NET Framework 4.8** solution using **legacy (non-SDK) `.csproj` files**.

- **Use MSBuild, not `dotnet build`.** Locate Visual Studio's `MSBuild.exe` (e.g., `C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe`).
- **Build command:**
  ```powershell
  & "<path-to>\MSBuild.exe" TabularEditorTest\TabularEditorTest.csproj /p:Configuration=Debug /m:1 /p:UseSharedCompilation=false /p:RunCodeAnalysis=false /v:minimal
  ```
  *(In sandboxed or constrained environments, `/m:1 /p:UseSharedCompilation=false` avoids MSBuild multi-node / Roslyn compiler server named-pipe hangs.)*
- **Run unit tests** using `vstest.console.exe` from Visual Studio's `TestWindow` directory:
  ```powershell
  & "<path-to>\vstest.console.exe" TabularEditorTest\bin\Debug\TabularEditorTest.dll
  ```
  Filter tests with `/TestCaseFilter:"FullyQualifiedName~<TestClassName>"`.
- **Adding new `.cs` files:** Because `.csproj` files are legacy format, any new `.cs` file **must** be explicitly registered with `<Compile Include="..." />` in `TabularEditor/TabularEditor.csproj` (or `TabularEditorTest/TabularEditorTest.csproj`).
- **Test project references:** `TabularEditorTest` does not directly reference `Newtonsoft.Json` (unlike `TabularEditor`); pass raw JSON strings when testing `Preferences.Load(json)`.

## Architecture & Coding Conventions

### Workspace Tabs (`tabCodeEditors`)
- The top workspace tab strip in `FormMain` is a `ThemedTabControl` (`UseEditorTabStyle()`) managed by `WorkspaceTabManager` (`TabularEditor/UI/WorkspaceTabManager.cs`).
- Default tabs (all visible by default, including **Explore Data**): `ExpressionEditor`, `CSharpScript`, `DaxQuery`, `ExploreData`, `ModelDiagram`, `PivotTable`, `RefreshHistory`.
- Users can drag-and-drop to reorder tabs, right-click a tab to hide it, and right-click the tab bar to show hidden tabs or reset order/visibility. Layout is persisted in `Preferences.Current.WorkspaceTabOrder` and `Preferences.Current.HiddenWorkspaceTabs`.
- **Never switch on `tabCodeEditors.SelectedIndex`.** Always compare `tabCodeEditors.SelectedTab` against the specific `TabPage` field (`pgExpressionEditor`, `pgCSharpScript`, `pgDaxScript`, etc.).
- When programmatically activating a workspace tab (e.g., `PreviewTableData`, `DefineInDaxQuery`, `RefreshModelData`), call `workspaceTabs.EnsureVisibleAndSelect(page)` so hidden tabs are automatically restored.

### Theming (Light & Dark Mode)
- `AppTheme` (`TabularEditor/UI/AppTheme.cs`) controls light and dark themes (`AppTheme.IsDark`).
- Any new control, dialog, tooltip, or `ContextMenuStrip` must support both themes (e.g., via `AppTheme.Apply`, `AppTheme.ApplyWorkspaceControl`, `AppTheme.ApplyContextMenu`, `AppTheme.ApplyToolTip`) and refresh cleanly when `ApplyWorkspaceTheme()` is called.
- **Dark-mode scrollbars on popups & custom controls:** `AppTheme.Apply(form)` only walks controls inside the form's control tree. Any `ListBox`, multiline `TextBox`, or scrollable control hosted inside a `ToolStripDropDown` / custom popup (or created lazily outside `AppTheme.Apply`) will render a bright white Win32 scrollbar in dark mode unless you explicitly call `AppTheme.ApplyScrollBarTheme(control)` on `HandleCreated` and on theme changes (which applies `SetWindowTheme(hwnd, "DarkMode_Explorer", null)`), or wrap standalone `ScrollBar` controls with `DarkScrollBar`.

### Preferences & Policies
- User settings are stored in `%LOCALAPPDATA%\TabularEditorNext\Preferences.json` via `TabularEditor/UIServices/Preferences.cs` (`Newtonsoft.Json` with `ObjectCreationHandling.Replace`).
- Always handle `null` or missing fields gracefully when loading older `Preferences.json` files.
- Respect enterprise policies in `Policies.Instance` (`DisableCSharpScripts`, `DisableWebDaxFormatter`, `DisableMacros`, `DisableUpdates`).

### UI & Repository Notes
- **UI language is English** (`FormMain` sets `CurrentUICulture` to `en-US`). Keep all UI labels, menus, dialogs, and messages in concise, idiomatic English.
- **Searching the workspace:** Exclude `packages/`, `bin/`, and `obj/` when searching files—`TabularEditor/bin/` may contain archived release/audit source snapshots that pollute search results.
- **Release pipeline:** Do not alter the signing order in `build-release.ps1` (`TOMWrapper.dll` must be signed before `TabularEditor.exe` so MSBuild timestamps stay consistent during installer packaging).
