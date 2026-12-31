<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="design/logo-dark.svg">
  <img src="design/logo.svg" width="120" alt="FaceMarq logo">
</picture>

# FaceMarq

**Face attendance for every unit, every shift.**

Punches from every gate, working time that explains itself, and reports payroll can trust.
Runs on your own server. Works with the face terminals you already have.

[Step-by-step guide](docs/guide.md) · [Install](docs/install.md) · [Move from another system](docs/switch-over.md) · [Try the demo](docs/demo.md) · [Develop](docs/developing.md)

![.NET 10](https://img.shields.io/badge/.NET-10-003E91?style=flat-square)
![PostgreSQL 18](https://img.shields.io/badge/PostgreSQL-18-003E91?style=flat-square)
![React 19](https://img.shields.io/badge/React-19-003E91?style=flat-square)
![Checks](https://img.shields.io/github/actions/workflow/status/Akashdipsaha/FaceMarQ/ci.yml?branch=main&style=flat-square&label=checks&color=00845A)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/today-dark.png">
  <img src="docs/images/today.png" alt="The Today page: arrivals through the day, who is present by unit, and what needs attention">
</picture>

</div>

## What it does

<table>
<tr>
<td width="50%" valign="top">

### See the day as it happens
Arrivals and departures against the shifts, headcount by unit, terminals that went quiet, and a short list of what needs a decision.

</td>
<td width="50%" valign="top">

### Know why a day counts as it does
Every day shows its punches, shift, lateness, overtime and corrections. Nothing changes without a name and a reason.

</td>
</tr>
<tr>
<td valign="top">

### Keep your terminals
Hanvon FaceID and FaceGo terminals report to FaceMarq after one change of address. People and faces are sent to them on their own.

</td>
<td valign="top">

### Turn any tablet into one
Open a page, pair it once. It recognises faces on the device, checks that they are alive, speaks three languages and works offline.

</td>
</tr>
<tr>
<td valign="top">

### Shifts the way mills run them
Three shifts, nights across midnight, automatic shift detection, rotating rosters, alternate Saturdays, holiday calendars per unit.

</td>
<td valign="top">

### Requests without paper
Leave, missed punches, duty and shift changes from the phone, to the right approver, straight into the register.

</td>
</tr>
</table>

<div align="center">
<img src="docs/images/register.png" width="49%" alt="Daily register with each person's day as a timeline">
<img src="docs/images/muster.png" width="49%" alt="Monthly muster">
<br>
<img src="docs/images/people.png" width="49%" alt="People directory">
<img src="docs/images/terminals.png" width="49%" alt="Terminals with their state">
</div>

<sub>All screenshots show a made-up company.</sub>

## Start in five minutes

**Windows:** build the `FaceMarq` folder once with `bash tools/package.sh` ([what that needs](docs/developing.md)), or get it from whoever looks after FaceMarq for you.
Copy it to any PC, double-click **2 Try FaceMarq**, create your account. No administrator rights, no downloads.
The [step-by-step guide](docs/guide.md) leads you from there to every terminal and every month end.

**Docker:**

```bash
git clone https://github.com/Akashdipsaha/FaceMarQ.git
cd FaceMarQ/deploy/docker
cp .env.example .env     # choose a database password
docker compose up -d --build
```

The [installation guide](docs/install.md) covers servers, certificates, ports, backups and tablets.

## How it is built

```mermaid
flowchart LR
  T[Hanvon terminals] -- TCP 8000, UDP 8001 --> L[Terminal link]
  K[Tablet terminals] -- HTTPS --> A
  B[Browsers and phones] -- HTTPS --> A[API and live updates]
  subgraph F [FaceMarq server, .NET 10]
    L --> P[Punch intake]
    A --> P
    P --> E[Attendance engine]
  end
  E --> D[(PostgreSQL 18)]
```

- **One server, clear parts.** A modular monolith in C#: each area is its own library, with one shared data model.
- **An engine without surprises.** Working time is pure code with no clock and no database, so the same punches always give the same day.
- **Faces stay yours.** Recognition runs with ONNX models on your own devices. No cloud, no outside requests.
- **Quiet, fast pages.** React with a small design system of its own, in light and dark, from phone to wall display.

| Folder | Holds |
| --- | --- |
| `src/FaceMarq.Core` | Attendance engine and permissions |
| `src/FaceMarq.Data`, `src/FaceMarq.Platform` | Database, sign-in, audit trail, live updates |
| `src/Modules` | People, time, terminals, faces, reports and the rest |
| `src/FaceMarq.Simulator` | Pretend terminals for testing |
| `web` | The web app and the tablet terminal |
| `deploy` | Docker and Windows installation |

## Privacy and security

- Faces, photos and identity numbers are encrypted with a key that is not in the database. Only the last four digits of an Aadhaar number are kept.
- Consent is recorded in the person's language, and can be withdrawn. Erasing a person removes face, photos and private details.
- Every query is limited to the units a user may see. Roles have fine-grained permissions, and changes land in an audit trail.
- Passwords are hashed with PBKDF2, accounts lock after repeated failures, and sessions can be ended from anywhere.

## State of the project

Working-time rules were checked against stored results of the system they replace. The connection to Hanvon terminals has been tested with a
simulator only, so begin with a single terminal. Recognition on tablets has not yet been measured with helmets, dust or
gate lighting.

FaceMarq is an independent product, written from scratch. Hanvon, FaceID, FaceGo and other names belong to their owners, who are not connected with it.
