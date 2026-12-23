# Tabular Editor Next 1.5.4

An independent fork of [Tabular Editor 2](https://github.com/TabularEditor/TabularEditor) for editing Power BI and Analysis Services tabular models. This fork adds a modern tabbed workspace for writing DAX, browsing Power BI workspaces, inspecting object lineage, analyzing report usage, tracking local version history, exploring data, building pivot tables, editing relationships in a model diagram, and refreshing connected models.

## Download

- [Portable ZIP](https://github.com/WesleyDieterich/TabularEditorNext/releases/download/v1.5.4/TabularEditorNext.1.5.4.Portable.zip) — extract the archive and run `TabularEditor.exe`.
- [Windows installer (MSI)](https://github.com/WesleyDieterich/TabularEditorNext/releases/download/v1.5.4/TabularEditorNext.1.5.4.Installer.msi)
- [Release notes and SHA-256 checksums](https://github.com/WesleyDieterich/TabularEditorNext/releases/tag/v1.5.4)

The fork's downloads are unsigned. **Tabular Editor Next** installs side-by-side with official Tabular Editor 2 using its own installation folder, Power BI Desktop External Tool entry, and local settings directory (`%LOCALAPPDATA%\TabularEditorNext`).

## What's different from official Tabular Editor 2

### Modern workspace, customizable tabs, and dark/light theming

- **Customizable workspace tabs**: Drag and drop workspace tabs to reorder them, right-click a tab to hide it, or right-click the tab strip to restore hidden tabs or reset order and visibility. Layout is persisted across sessions.
- **Persistent Properties pane**: The **Properties** panel is available across all workspace tabs, not only in the Expression Editor.
- **Modern UI & vector icons**: Crisp theme-aware vector icons across toolbars, menus, and the Model Explorer, unified rounded command bars, buttons, dropdowns, grids, and dark-mode scrollbars throughout the app.

### Power BI sign-in and Workspace / Semantic Model browser

Sign in with your Microsoft account directly from the main toolbar (persisted across sessions via encrypted local MSAL token cache with WAM/broker support). Use the searchable **Workspace** and **Semantic model** dropdowns in the Model Explorer to browse workspaces and connect to semantic models over XMLA without leaving the main window.

### High-performance ScintillaNET code editor & offline DAX Formatter

- **ScintillaNET editor**: Replaces `FastColoredTextBox` across **Expression Editor**, **DAX Query**, and **C# Script** for smooth editing and selection even on very large DAX expressions.
- **Offline DAX Formatter (`F6`)**: Formats DAX expressions and queries completely offline using the built-in ANTLR `DAXLexer` (short-line format, zero external API calls, instant execution) in both the **Expression Editor** and **DAX Query** tabs.
- **Go to Measure**: Right-click any measure reference in the **Expression Editor** or **DAX Query** to open it directly (**Go to Measure**) or open it in a background tab (**Open Measure in Background Tab**).
- **Roslyn C# scripting**: Compiles C# scripts in-memory with Roslyn (`Microsoft.CodeAnalysis.CSharp`), supporting modern C# syntax.

### Model Explorer search & navigation

- **All items & Fuzzy search**: Search across tables, folders, measures, columns, and all other model objects simultaneously (`All items` by default), with optional **Fuzzy search** (word-order, accent-insensitive) and per-section search scope flags (**Data Sources**, **Functions**, **Perspectives**, **Relationships**, **Roles**, **Shared Expressions**, **Tables**, **Translations**) persisted across sessions.
- **Smart tree expansion**: Clearing the search box automatically restores the tree's pre-search expansion state. Right-click expandable nodes for **Expand**, **Collapse**, **Expand All**, and **Collapse All**.
- **Streamlined editing**: Double-click to open an object in the Expression Editor (single-click updates Properties), `F2` or right-click **Rename** / **Edit** in the context menu.

### Object Lineage

Drag measures, columns, tables, or **Shared Expressions** from the Model Explorer onto the **Object Lineage** canvas (or right-click and choose **Show Object Lineage**) to inspect upstream and downstream dependencies left-to-right across multiple tabs with unified lineage rules and overlap-free edge routing. Click any node to open a floating read-only DAX/M preview card with **Copy**, **Focus Lineage**, and **Edit in Expression Editor**. Supports Direct Lake / M partitions when tracing Shared Expressions.

### Report Usage (preview)

Analyze connected Power BI and Paginated (`.rdl`) reports across selected workspaces in parallel to identify **Direct**, **Indirect**, and **Unused** measures, columns, and tables — including Fabric PBIR / PBIR-Legacy definitions — with summary visuals and multi-select **Hide** / **Delete** actions in memory.

### Local Version Control (preview)

Automatically records local per-model version snapshots on every successful **Save** (`Ctrl+S`), with period filtering, accent-insensitive search, side-by-side color-coded **Before / After** diffs, and **surgical revert** of selected versions directly in memory (with conflict detection, Power BI governance checks, single `Ctrl+Z` undo, and pending-save review).

### DAX Query workspace

Keep multiple DAX scripts open in tabs. Drag tabs to reorder them, double-click to rename, or pin frequently used scripts. Save a tab as a `.dax` file once and subsequent saves update that file. On a connected model, press **F5** to run a query in the background while the editor stays responsive, or **F6** / **Format DAX** to format it offline. The results pane shows elapsed time, and **Cancel** lets you stop the query.

![Dark-mode DAX Query editor with two query tabs and a sample AdventureWorks query](Documentation/Fork/dax-query.jpg)

### Expression Editor with tabs

Open multiple model expressions and switch between them without losing edits. Tabs support renaming, closing, and saving individually or together. Saving an expression applies it to the model in the editor. Saving the model is a separate action with a confirmation prompt before writing to the server.

![Expression Editor with two AdventureWorks measures open and the Properties panel beside the formula](Documentation/Fork/expression-editor.jpg)

### Explore Data and filter results

Right-click a table and choose **Preview Data** to open up to 1,000 rows in **Explore Data**, with one pinnable tab per table. Both **Explore Data** and **DAX Query** use a modern results grid with automatically sized columns, vector data-type icons, per-column **Basic** (with fuzzy search) and **Advanced** filters (including a date calendar picker), and Excel export.

### Pivot Table

Build a matrix from a connected model using rounded field cards (**Rows**, **Columns**, **Filters**, and **Measures**) with searchable fuzzy dropdowns, drag-to-reorder field chips, and instant filter editing. The matrix uses grouped headers, model formatting, right-aligned measure columns, and each field's **Sort By Column**. Use **Use local measure expressions** to test edits applied in the editor before saving them to the service.

### Filter dump measure

Right-click tables, columns, display folders, hierarchies or levels and open **Filter Dump Measure** to generate a measure that reports which columns are directly filtered (`ISFILTERED`) and lists up to 3 of the values each one keeps (change `__MaxValues` in the generated DAX for more). You can **Add to Model** as an undoable measure or **Define in DAX Query** to insert a query-scoped `DEFINE MEASURE` into the active query tab. **(Selection)** uses the columns you selected (Ctrl+click can pick columns from different tables), and a selected table includes all of its columns, hidden and calculation-group columns too. **(All Tables)** covers every table in the model. The measure returns BLANK when nothing is filtered, so it doesn't add rows to visuals.

![Filter Dump Measure submenu on two selected columns, with the generated DEFINE MEASURE in a DAX Query tab](Documentation/Fork/filter-dump.jpg)

### Model Diagram

The **Model Diagram** tab draws tables as cards and relationships as lines, similar to the model view in Power BI Desktop. Scroll directly with the mouse wheel to zoom. Relationship columns are pinned to the top of each card. **All tables** shows the whole model. Custom layouts hold only the tables you add, either by dragging them from the model tree or with **Add related tables**. You can select several cards with Ctrl+click or a Shift+drag box, then move, resize, or collapse them. Layouts and card sizes are saved per model.

Drag a column onto a column in another table to create a relationship, or double-click a line to edit one. The relationship dialog sets cardinality, cross filter direction, active state and security filtering. On a connected model, **Detect from data** sets cardinality from the data. OK is blocked, with an explanation, when a change would create ambiguous filter paths, mismatched data types, or duplicate relationships. Each create, edit, or delete is a single undo step.

![Model Diagram with a custom layout around the cliente table and the Edit relationship dialog open](Documentation/Fork/model-view.jpg)

### Refresh tables and models

On a connected model, right-click a table or the **Model** node and select **Refresh Data**. Choose a refresh type such as **Full**, **Calculate**, or **Only Data**. After saving a connected model, the editor can offer to run **Calculate** for tables with pending objects. **Refresh History** is always visible with color-coded statuses and keeps a local record of runs started by the editor across models and sessions. Select **View details** or double-click a run to see its timings, server messages, and TMSL command.

### Workspace shortcuts

**Ctrl+S** saves the active script when a DAX query or C# script editor has focus; in the Expression Editor it applies the active expression to the model and then saves the model; elsewhere it saves the model, and the save confirmation warns when expression tabs still hold unapplied edits. **Ctrl+Shift+S** (File > Save all) applies every expression tab's edits and then saves the model. **Ctrl+W** closes the active tab and warns about unsaved edits where applicable. **F6** formats DAX offline in the Expression Editor and DAX Query tabs.

### Color previews in DAX

Hex colors in DAX strings (`"#2B8A3E"`, `"#ABC"`, `"#1C7ED680"`, or inside SVG markup like `fill='#F59F00'`) are shown on a chip of their own color in the **DAX Query** and **Expression Editor**. **Ctrl+click** a color to open a color picker with a saturation/brightness square, a hue bar, and an opacity bar for 8-digit colors. The text updates as you pick and keeps its letter case and length. Click the original color on the right of the header to go back to it, press **Esc** to cancel, or press **Enter** or click elsewhere to keep it. A whole picker session undoes in one step. Turn the previews off under **Preferences > DAX > Editing**.

## Documentation and license

- [Getting Started with Tabular Editor 2](https://docs.tabulareditor.com/te2/Getting-Started.html)
- [Advanced Scripting](https://docs.tabulareditor.com/te2/Advanced-Scripting.html)
- [Official Tabular Editor 2 release history](https://github.com/TabularEditor/TabularEditor/releases)
- [MIT license and original copyright notice](LICENSE)
