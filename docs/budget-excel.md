# Excel export and import of the budget: requirements

Built in `src/Alfred.Draft/Budget/BudgetWorkbook.cs` with the framework's zip and XML classes; no library was added. `src/Budget.Tests/WorkbookChecks.cs` tests it with synthetic data.

## Export

One workbook for the chosen year, as shown on screen. It looks and calculates like the owner's source workbook, which is not in the repository. Its second sheet is left out.

| Part | Requirement |
| --- | --- |
| Standard monthly transfer | A cell at the top. December's transfer is a formula referring to it. The app stores no such figure, so the cell gets December's budgeted transfer, and 0 when December has none. |
| Columns | One per month from the year's first month with any amount (transfer, typed balance or cost) to December, then Pr. år and Pr. md. Pr. md. is Pr. år divided by the number of months shown. |
| Rows | Balance rows, then each section with its heading, its lines and their parts, then the expense total and closing balance. |
| Available | Transfer plus the balance carried over. |
| Carried over | The month before's closing balance. A typed balance is a typed figure. |
| A line with parts | The SUM of its parts, in every month. |
| Expense total | A SUM over the lines. Parts are counted once, through their line. |
| Closing balance | Available plus the expense total. |
| Colours | Green above zero and orange below, as conditional formatting; grey section headings. |
| Grouping | The rows of the parts form one outline level, collapsed and hidden. |

The source workbook's July total counts the parts of one line twice, because its SUM range takes in both the line and its parts. The export must not copy that. A test with synthetic data must show that parts count once, in the app's totals and in the exported formulas.

## What cannot come from the app's data

- **Which months of a line were a SUM and which were typed.** In the source some lines with parts have typed or empty cells in some months. The app knows only the sum of the parts, so the export writes SUM in every month.
- **A typed figure that differs from its parts.** The app holds the difference as a part of its own (from the import of the workbook, or "Difference" from Budget status). It is exported as that part, inside the SUM.
- **The standard monthly transfer** as a figure of its own; see above.
- **Fonts, column widths, label texts and other fixed looks** are not budget data. The export code has to carry them.
- **Text or figures outside the budget's rows** in the source are not kept.

Hidden rows can be reproduced: in the source they are exactly the rows of the parts.

## Import

The workbook has the same structure as the source workbook. The user chooses the year, is asked before an existing year is replaced, and the result waits for "Gem". A file with another structure is refused and changes nothing.

- Only the first sheet is read, from the month header row ending in Dec. Files over 2 MB are refused.
- A typed "Rest fra forrige md." is a known balance. The export types the first month's carried balance, so it comes back as a known balance.
- A figure on a line with parts that differs from their sum becomes a part called "Difference".
- A figure on a row without a name refuses the whole file.
- Replacing a year removes its links to postings when it is saved.
