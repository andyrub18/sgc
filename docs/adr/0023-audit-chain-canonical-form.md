# ADR-0023: The audit chain's canonical form

- **Status:** Accepted
- **Date:** 2026-12-09
- **Deciders:** Project owner
- **Related:** [ADR-0014](0014-tamper-evident-audit-log.md) (amended: what the hash covers), [ADR-0022](0022-audit-facts-are-integration-events.md) (amended: what a fact's data may hold),
  [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0015](0015-dependency-licensing-policy.md), [Phase 0](../phases/00-foundations.md) tasks F3 and F2b

## Context

- **ADR-0014** says that `hash = SHA-256(prev_hash ‖ canonical_json(entry without hash))`, that the canonical JSON follows RFC 8785
  ("sorted keys, no insignificant whitespace, UTC ISO-8601 timestamps"), and that golden files cover it.
  It doesn't say what the JSON holds: which members, or how ids, instants, addresses and details are written.
- **Every byte of the form is permanent.** An entry can't be changed once appended (task F1), and verify recomputes each hash from the stored row.
  A form that drifts, such as a new member or another timestamp precision, makes every earlier entry look tampered with.
- **Others must compute it too:** the verify CLI that ADR-0014 plans, an on-premise operator, and an auditor who checks a chain with their own tool.
  Since task F3 (PR #27), the form exists as code, golden files and phase notes, and nowhere as a definition.
- **Postgres changes some values on the way in:**
  - `jsonb` reorders keys and drops whitespace, but keeps every digit of a number (`numeric`);
  - `timestamptz` keeps whole microseconds, while a `DateTimeOffset` has 100 ns ticks;
  - `inet` drops an IPv6 zone, and Npgsql reads an address stored with a netmask (`203.0.113.7/8`) as the address alone;
  - `varchar(n)` silently cuts an overlong string when the excess is spaces, and refuses it otherwise;
  - `text` and `jsonb` refuse a NUL character.
- **RFC 8785 reads numbers as IEEE 754 doubles** and rounds the digits a double doesn't keep: `9007199254740993` is written `9007199254740992`,
  and `2.0000000000000001` is written `2`. `jsonb` keeps those digits, so an edit that only changes them leaves the hash unchanged.
  F3's tests showed it on Postgres: `2` edited to `2.0000000000000001` verified as intact until the rule below was added.
- **Facts' details come from C# objects** (ADR-0022, `IAuditFact.Data`). A `long` id beyond 2^53 or a `decimal` amount becomes such a number when serialized.

## Decision

**An entry's hash covers form 1, defined here: the RFC 8785 JSON of every column of `audit.entries` except the two hashes, written in fixed formats,
and stricter than RFC 8785 in one way: a number must have no more digits than a double keeps.**

### The hash

- `hash = SHA-256(prev_hash ‖ form)`. A tenant's first entry has `seq` 1 and 32 zero bytes as its `prev_hash`.
  Each next entry has the previous `seq` plus 1, and the previous entry's `hash` as its `prev_hash`.
- The form is the UTF-8 encoding, without a byte order mark, of one JSON object written as RFC 8785 writes it:
  - members sorted by the UTF-16 code units of their names, and no whitespace;
  - in strings, only `"`, `\` and U+0000 to U+001F escaped: `\b \t \n \f \r`, or lowercase `\u00hh`. Every other character is written as it is;
  - numbers as ECMA-262 writes them (`1e+21`, `0.000001`, `-0` as `0`).

### The members

Sixteen members, always present, named as the columns. An empty value is `null`.

| Member | Written as |
| --- | --- |
| `id`, `tenant_id` | UUID string, lowercase with hyphens |
| `seq` | Number |
| `occurred_at`, `recorded_at` | String, UTC, `yyyy-MM-ddTHH:mm:ss.ffffffZ`: always six decimals, cut to the microsecond, never rounded |
| `actor_user_id`, `on_behalf_of_user_id` | UUID string, or `null` |
| `action` | String, never `null` |
| `actor_display`, `subject_type`, `subject_id`, `subject_display`, `user_agent`, `correlation_id` | String as stored, or `null` |
| `ip` | String, as .NET's `IPAddress.ToString()` writes it, which follows RFC 5952: dotted IPv4; IPv6 in lowercase with the longest run of zero groups as `::` and a single zero group kept; `::ffff:192.0.2.1` for an IPv4-mapped address. No zone, no netmask. Or `null` |
| `data` | The details object itself, in the same form, never its stored text. `{}` when there are none |

The first golden entry, whose hash is `1abe16c015867c719f0f2967d54f7eadd0d7a042a98602d1881a8ceb74c2250a`:

```json
{"action":"identity.user.signed_in","actor_display":"Marie-Ange Pierre-Louis","actor_user_id":"0193a1b2-c3d4-7e5f-8a9b-1a2b3c4d5e6f","correlation_id":"4bf92f3577b34da6a3ce929d0e0e4736","data":{"firstSignIn":true},"id":"0193a1b2-c3d4-7e5f-8a9b-000000000001","ip":"203.0.113.7","occurred_at":"2026-12-09T15:15:30.123456Z","on_behalf_of_user_id":null,"recorded_at":"2026-12-09T15:15:31.000000Z","seq":1,"subject_display":"Marie-Ange Pierre-Louis","subject_id":"0193a1b2-c3d4-7e5f-8a9b-1a2b3c4d5e6f","subject_type":"user","tenant_id":"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b","user_agent":"Mozilla/5.0 (X11; Linux x86_64; rv:146.0) Gecko/20100101 Firefox/146.0"}
```

### Stricter than RFC 8785

- **Numbers.** A number in `data` must have the same decimal value as the shortest text of its double, which is how the form writes it.
  `9007199254740993`, `2.0000000000000001`, `1e-400` and `333333333.33333329` are refused. The same number written another way
  (`1.50`, `15e-1`, `1E30`) is accepted, and written as RFC 8785 writes it. So accepted details always give RFC 8785's bytes,
  and any RFC 8785 implementation verifies an untampered chain.
- **Big and exact numbers go as strings, by type** (amends ADR-0022). When the appender serializes a fact's `Data`, it writes every `long`, `ulong`,
  `decimal`, `Int128`, `UInt128` and `BigInteger` value as a JSON string, whatever its value. The smaller integer types (`int`, `uint` and below),
  `double` and `float` stay numbers: below 2^53, or written in their shortest round-trip text, they always pass the rule. A small id in a test and a large one in production then serialize the same way, so the rule can't fail only in production.
- **Strings fit their column.** Each string column is no longer than its column, counted in UTF-16 code units (never fewer than the characters Postgres counts),
  and holds no NUL character. The appender cuts and cleans before it hashes (F2b), and the factory refuses what's left.
- **As in RFC 8785,** a duplicate key, a lone surrogate, NaN and an infinity are refused.

### Writing and verifying

- **Writing:** the factory (`AuditEntry.Chain`) computes the hash from the values Postgres will store (instants in UTC cut to the microsecond, an address without its zone),
  never from JSON text.
- **A fact the form refuses can never be appended.** The appender sends it to the dead letters without retrying, with ADR-0022's exception for messages that can't succeed.
  Each audited event's integration test appends a real fact (`backend.md`), so a refused shape shows up before it ships.
- **Verifying:** verify recomputes the form from the row as read. These rows are broken links (`hash_mismatch`), since the factory never writes them:
  - a row it can't read: a nil UUID as an id, an instant beyond the year 9999, an address with a netmask (the module reads `ip` through `NpgsqlInet` to see it);
  - a row whose details the form refuses.
- **Golden files** (`backend/tests/Sgc.Modules.Audit.Tests/Golden/`): five entries and their hashes, the reference for anyone who computes the form.
  Tests read them and never rewrite them.

### Changing the form

- Form 1 is never edited. Entries don't record their form, so a form 2 needs:
  - a new ADR;
  - a column that names each entry's form, `1` for existing rows;
  - verify choosing the form entry by entry;
  - new golden files next to the old ones.
- **Not a change of form:** a new `action`, or new members in a fact's `data`, which evolves by addition (ADR-0022).
- **A change of form:** a new column in `audit.entries`, a renamed column, or another format for a member.

## Consequences

### Positive

- One written definition that the CLI, operators and auditors can implement without reading SGC's code, and golden files to check it against.
- The hash covers exactly what Postgres stores. A stored value can't change without breaking the chain, short of rewriting it to its end (ADR-0014's limit, which anchoring covers).
- A fact with the wrong shape fails in its test, or at worst in the dead letters, never as an entry that looks tampered with for good.
- Untampered entries are plain RFC 8785, so an auditor's standard JCS tool verifies them.

### Negative / costs

- `audit.entries` can't gain a column without a form 2, which means a migration, a new ADR and verify code for both forms.
- In stored details, ids typed as `long` and amounts read as strings (`"amount": "1250.00"`), even where a reader would expect numbers.
- The appender cuts long display names and user agents before storing them, so the log keeps the cut text.
- An auditor's standard JCS tool rounds numbers, so it doesn't catch an edit that only changes digits a double drops. SGC's verify and the CLI do.
- The form depends on .NET's `IPAddress.ToString()` and on the culture-invariant formats of its writer. Tests pin both, and a change in a .NET release would fail them.

### Follow-ups

- [ ] F2b: the appender serializes `Data` with the number rule, cuts strings and removes NUL characters, and sends a fact the form refuses to the dead letters.
- [ ] The verify CLI (Phase 0 Follow-ups) implements this form and checks itself against the golden files.
- [x] On acceptance: ADR-0014 and ADR-0022 become `Accepted, amended by ADR-0023`.
- [ ] `backend.md` gets the number rule with F2b's `IAuditFact` rules.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Plain RFC 8785, numbers rounded | The standard, and any JCS tool computes it. But `jsonb` keeps the digits rounding drops, so an edit of `2` to `2.0000000000000001`, or of an id beyond 2^53, leaves the chain intact (F3's test) |
| Hash Postgres's own text of the row (`row_to_json`, `jsonb::text`) | The hash would follow Postgres's output format, which can change between versions. The factory couldn't hash before the insert, and a CLI reading an export would need Postgres's exact formatting |
| Store the hashed bytes in a column and hash them as they are | Verification becomes trivial, but the columns that users, the log page and exports read aren't what's hashed unless verify compares them with the stored form too: the same work, plus a second copy of every entry |
| Every number in `data` as a string (`JsonNumberHandling.WriteAsString`) | Simple and lossless, but counts and flags lose their type for every reader of the log, for no gain on small integers |
| Deterministic CBOR (RFC 8949, section 4.2) | Exact numbers and types, but binary: auditors and support can't read what's hashed, and ADR-0014 chose JSON |
| A JCS package: the RFC's reference code (`cyberphone/json-canonicalization`, Apache-2.0, not on NuGet) or `Jcs.Net` 0.2.0 (MIT, first published 2026-11) | Both licenses comply with ADR-0015. But both round numbers as the RFC requires, so the exact-number rule would still be ours. `Jcs.Net` is young and pre-1.0 for a format kept forever, and our writer is about 300 lines tested against the RFC's own vectors (rule 7) |
