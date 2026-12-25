# Go Live

A game in C#. You join a private bank on the day its new app launches, and the app is empty. Every ticket you ship switches on another part of it: balances, payments, cards you can program, forex, loans. You write the code, a pipeline tests and deploys it, and simulated clients start to use it while you watch.

![Shipping a ticket: the pipeline is halfway through a canary release](docs/pipeline.webp)

## Play

**In the browser, with nothing to install:** on GitHub, choose *Code*, *Codespaces*, *Create codespace*. The game builds and opens by itself after a few minutes.

**On your computer**, with the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a current [Node 22 or 24](https://nodejs.org):

```
dotnet run --project src/GoLive.Api
```

The first run also builds the web client. Then open http://localhost:5080. Your save is in `src/GoLive.Api/App_Data`.

**With a real SQL Server**, using Docker: create a file called `.env` that says `SQL_PASSWORD=` and a password of your own, with capitals, digits and a symbol. Then:

```
docker compose up --build
```

## How a ticket goes

1. Pick one from the sprint board. There are 36, in 8 sprints.
2. Write the code in the editor. It completes and explains C# as you type, because the real compiler is behind it.
3. Run the tests. Each one gets a bank of its own, and a failure says what the client would notice.
4. Ship it. The pipeline builds, checks, tests, runs the older tests again, and deploys to the bank that is already running.
5. Use it. The phone on the right calls your endpoint. The back office shows what arrived in the CRM or the AML monitor. Operations shows the traffic, the traces and the logs.

You earn up to three stars: one for shipping, one for doing it without hints, and one for clean code and the extra tests. Wingman, your AI pair programmer, always sounds sure of itself and is often wrong. You get XP for noticing. When you have had enough of instructions, the Lab deploys whatever you like.

![Operations: Dynamics 365 is down, and the services that depend on it show it](docs/operations.webp)

## What you practise

| From the job description | In the game |
|---|---|
| C#, .NET, REST APIs | 21 tickets: accounts, transactions, transfers, idempotent payments, approvals, vouchers, insights and more |
| Microservices, shared services | Each ticket is a module that belongs to a service, and talks to other systems through HTTP and events |
| D365, AML, KYC | Read and write CRM records with OData, onboard clients through KYC, write the rules that catch money laundering |
| Angular, TypeScript, HTML, CSS | Two components that then run inside the phone, and a responsive website that is measured at several widths |
| SQL Server, Azure SQL | A window function, a table design, and an index that has to turn a scan into a seek |
| Azure App Service and Functions | Bicep for the first, a Service Bus trigger and a timer for the second |
| Docker, Kubernetes | A Dockerfile and a Deployment to repair |
| Bicep, Terraform | The same bank, described in both |
| Azure DevOps, CI/CD, GitOps | A pipeline, and an Argo CD application with a canary. Your canary steps are then used for your releases |
| Testing | You write tests, and the game breaks the code on purpose to see if they notice |
| Secure coding, peer review | Two pull requests to review, one of them written by an AI, and a quality gate on everything you ship |
| Monitoring, logging, incidents | Three incidents, an audit log without personal data, and buttons to break any system |
| High availability, performance | Timeouts, retries, caching, and at the end Black Friday: thirty seconds of load, during which the CRM fails |
| Agile delivery | Sprints, a board, and an architecture board with questions |
| AI tools such as Copilot | Wingman, and the judgement not to believe it |

## What is real, and what is not

**Real:** your C# is compiled by Roslyn and runs in ASP.NET Core with EF Core. Your Angular is compiled by Angular. Your SQL is parsed by Microsoft's T-SQL parser. The load test sends thousands of real requests to your code.

**Simulated:** Dynamics 365, KYC, the payments hub, treasury and the other systems are small HTTP services inside the game, with realistic latency and faults. Wingman is scripted, so it needs no account and no key. Your Dockerfile, Kubernetes, Bicep, Terraform and pipeline files are parsed and checked, but nothing is built from them and nothing goes to Azure. Pods and images are part of the story. Timers do not wait for one in the morning: you press *Run now*.

**SQL:** without Docker, everything runs on SQLite, and your T-SQL is translated for it. With Compose, the live bank runs on SQL Server, statements query included. The tests still use SQLite, because each one needs a fresh database in milliseconds.

Kestrel Private Bank does not exist, and the game has no connection to any bank. The clients, the money and the ID numbers are made up.

## Keep it on your own computer

The game runs the code that you type. That is what it is for, and it means that anyone who can reach it can run code on your computer. So it only listens on localhost, refuses requests from other websites, and Compose publishes its port to 127.0.0.1 only. Keep it like that, and leave a Codespaces port private.

The compiler refuses files, processes, raw sockets and reflection in tickets. This prevents accidents. It is not a security boundary, so do not paste code that you do not trust.

## For developers

| | |
|---|---|
| `src/GoLive.Bank` | What a player's code sees: `IBankModule`, `BankDb`, the entities |
| `src/GoLive.InternalSystems` | CRM, KYC, AML, payments hub, cards, treasury, market data and credit bureau |
| `src/GoLive.Studio` | The compiler, the quality gate, the test bank, the SQL lab |
| `src/GoLive.Quests` | Every ticket, with its tests. `Content/<ticket>` has the text, the starter and the solution |
| `src/GoLive.Api` | The game: progress, pipeline, live bank, traffic, chaos, load test |
| `src/golive-web` | The Angular client |
| `deploy`, `azure-pipelines.yml` | Kubernetes, Argo CD, Bicep, Terraform and the pipeline, for the game itself |

```
dotnet test                                  # every solution passes, every starter fails, Wingman is as wrong as it says
cd tests/e2e && npm ci && npm test           # plays in a browser, needs npx playwright install chromium
cd src/golive-web && npm start               # web client with live reload, on port 4200, next to a running API
```

To deploy the game to a cluster, create the registry and the cluster with either `deploy/bicep` or `deploy/terraform`, point Argo CD at `deploy/gitops/application.yaml`, and play through `kubectl port-forward -n golive deploy/studio 5080:8080`. There is no public address on purpose. These files are checked by the Bicep compiler, `terraform validate` and the Kubernetes schema, and have not been applied to a real subscription.
