`tabsale.db`, `theme.json` and `uploads/` are the data folder of the TapSale of before (SQLite, `dev` at 9a21092), made by its own migrations, entities and password hasher:
`MakeOldDatabase.cs.txt` is the program (a console project with a reference to the old `src/TapSale.Web`). `TakeoverTests` moves it into the new server. It holds the two faults
of before that the new tables refuse: two open shifts of one person, and a sale that was cancelled twice. Everybody's password is `Start12345`.
