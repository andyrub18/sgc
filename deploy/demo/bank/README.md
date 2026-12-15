# Banque Démo

The org chart of a fictional Haitian bank, for Phase 1's exit demo (`docs/phases/01-organization-and-access.md`, §1) and its tests.
Every name is invented, and every address is at `demo.test`, which can't receive mail.

| File | What it holds |
| --- | --- |
| `units.csv` | 12 units: the general management, six directorates, the branch network and four branches. |
| `positions.csv` | 30 positions in those units, with their reporting lines and each unit's head. |
| `positions-invalid.csv` | `positions.csv` with one bad line (line 23, a position in a unit that doesn't exist), for the dry run's error. |
| `people.csv` | 6 people and the position each holds, for the invitations and the assignments. |

The files are UTF-8, comma-separated, with LF line endings. Organization → Import reads them (B7, B8): `units.csv` and `positions.csv` first,
then `people.csv` once the positions exist. In `people.csv`, a `start_date` begins at midnight in the browser's time zone, and an empty one means the moment of the import.

`DemoFilesTests` (`backend/tests/Sgc.IntegrationTests/Organization`) imports them as the exit demo does. Change a file and the test together.
