# Synthetic Poke Genie CSV fixtures v1

These rows, stats and dates were invented for this repository. The `Pokemon Number` and `Pokemon` header variants are based on publicly documented export column names. The optional costume, nickname and shiny columns exercise parser support and do not establish that every version of Poke Genie supplies them.

- `first-import.csv` covers matching, two identical Pokémon as separate copies, a quoted CP, regional form, costume, unknown number and missing IV.
- `decimal-comma.csv` covers a UTF-8 BOM, CRLF, semicolons, comma-decimal levels and quoted fields.
- `invalid-header.csv` resembles a spreadsheet with Pokémon names but lacks the mandatory export columns.

The project still needs approved, anonymised exports from real app versions to verify their dates, flags, localized headers and form/costume labels.

Column names are documented in [current column names](https://www.reddit.com/r/PokeGenie/comments/w2c3xu) and an [alternate export header](https://github.com/wsiso826/Pokemon_Go_Database_Creation-Visualization_Project/blob/main/poke_genie_export.csv).

- `partial-retry.csv` has two intentional identical copies and two rows that a pre-recovery build skipped. Its rows are synthetic.

`collection-list.csv` exercises Collection search, sort, quick filters, duplicate copies and the optional positive `Mega Level` marker. It contains synthetic scores and names.
