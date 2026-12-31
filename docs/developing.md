# Working on FaceMarQ

FaceMarQ is one server (ASP.NET Core on .NET 10, PostgreSQL 18) and one web app (React). The server is a
modular monolith: every area is a class library that plugs into the host.

```
src/FaceMarq.Core        attendance engine, permissions. No database, no web.
src/FaceMarq.Data        tables, migrations, encryption, audit trail
src/FaceMarq.Platform    sign-in, settings, files, live updates, DayKeeper, PunchIntake, Excel, mail
src/Modules/FaceMarq.*   one library per area: People, Time, Requests, Today, Setup, Reports, Terminals, Faces, Bridge
src/FaceMarq.Server      host, demo company, console commands
web/src/ui               the UI kit. Import from '@/ui'
web/src/app              frame, API client, session, live updates
web/src/modules/*        the pages of each area
```

## Rules of the house

**Server**

- A module implements `IModule`. Endpoints are minimal APIs under `/api/<area>`. Each one says what it needs:
  `.Needs(Permissions.PeopleEdit)`, `.OwnData()` for the signed-in person's own things, `.Open()` only when it protects itself.
- Request and answer types are public records in a namespace that ends in `.Api`. `npm run types` turns them into TypeScript
  (`web/src/api/<module>.ts`). Record names are unique across the product.
- `Db` limits every query to the units the user may see. In background work it sees everything. Use `IgnoreQueryFilters()` only with
  a reason in a comment. When a request names an id (unit, device, employee), load it through the filtered set, so foreign ids fail with `Problem.NotFound`.
- Mistakes a user can fix: `throw new Problem("What to do.", "fieldName")`.
- Clock times (`DateTime`) are local. Moments (`DateTimeOffset`) are UTC. Today is `Clock.Today`, never `DateTime.Now`.
- Punches come in through `PunchIntake` only. Days are written by `DayKeeper` only: after changing anything that matters for a day
  (rules, roster, holidays, leave, punches), call `Rebuild` for the people and dates concerned, or start it with `Tasks` when it is more than about 200 people.
- `Day` is what reports and lists read. Do not work out lateness, hours or presence a second time.
- Entities that implement `IAudited` are written to the audit trail when saved. For exports, bulk updates and other events call `db.Audit(...)`.
- The version before has to run on the database of the new one, because an update that does not start goes back to it. So migrations only add:
  tables, and columns that are optional or have a default. Remove what is no longer used one version later. `MigrationTests` watches this.
- Every push to main that passes the checks is published, and servers offer it to their administrators. The subject line of the commit is what they read under *What is new*.
- Long work: `Tasks.Start`. Something just happened: `Live.Send`. Problems that last: `Alerts.Raise` and `Resolve`.

**Web**

- Pages are listed in `web/src/modules/<area>/index.tsx` as `Screen`s and found by themselves. `words` holds what people may search for.
- Read with `useApi`, change with `useSend`, show or hide by `useSession().can(...)`. Reload with the first part of the path: `refresh('people')`.
- Nobody loses what they typed: a dialog with `onSubmit` asks by itself before it closes, a page with a form of its own calls `useUnsaved(changed)`.
- Build from `@/ui`. A new part goes into the module's folder; new icons into `tools/icons.txt`, then `npm run icons`.
- Styles: tokens only, no hex values. Module styles go into `web/src/modules/<area>/<area>.css` inside `@layer pages`, imported by the page.
- Quiet and professional: neutral surfaces, one accent, colour only for states, and never colour alone. No emojis, gradients or exclamation marks.
- Plain words: a button says what it does ("Send 12 people"), errors say what to do. The same thing has the same name everywhere.
- Every page works at 390 px and at 1920 px, in light and dark, with keyboard only, and has a loading, an empty and an error state.
- Lists keep their filters in the address, so a page can be bookmarked and shared.

**Everywhere**

- No real names, numbers, addresses or company names in code, tests, comments or docs. Test data is made up; network addresses come from 192.0.2.0/24.
- Comments explain why, not what. No unused code.

## Glass and motion

Screens are panes of frosted glass over one still sky. It must feel calm, so these rules are not a matter of taste:

- Panes on the page: `.panel`, or `background: var(--glass); border: 1px solid var(--glass-line); border-radius: var(--r-3); box-shadow: var(--shadow-pane)`. No `backdrop-filter` there: the sky behind is smooth already, and dozens of blurred panes make scrolling stutter.
- Things that float over moving content (menus, drawers, dialogs, sticky bars): `var(--glass-float)` with `backdrop-filter: var(--frost)`. The shared components do it.
- Cells and headers that text slides underneath stay solid: `var(--surface)`. Fields: `var(--glass-field)`. Never a pane inside a pane; divide with a hairline and space.
- Animate only `opacity` and `transform`, 120 to 260 ms, never `height`, `width`, `top` or a scale on text. No bouncing. Nothing moves in a loop except a spinner.
- Nothing may jump. Reserve room for what comes later (images have sizes, messages have a line, numbers use `.num`). Live updates change values in place; new rows never push away what somebody is reading. Moving to another page waits for its first data (`web/src/app/router.tsx`), so load what the first look needs in parallel with `useApi`, not one after the other.
- `FACEMARQ_USER=admin node tools/smooth.ts <address> [path]` measures it. Every page must be "calm".

## The Windows download

`bash tools/package.sh` (Git Bash on 64-bit Windows, .NET 10 SDK, Node 26, after `npm ci`) builds `dist/FaceMarQ`, about 320 MB: server, web pages, database,
the double-click files and the printed guide. Copy the whole folder to the computer where FaceMarQ is to run.
