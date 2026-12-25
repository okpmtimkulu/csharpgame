/** The shapes that the game API answers with. */
export type QuestKind = 'csharp' | 'sql' | 'infra' | 'angular' | 'web' | 'review' | 'loadtest';

export interface QuestSummary {
  id: string; number: number; title: string; kind: QuestKind; type: string; service: string; from: string; xp: number; tech: string[];
  unlockText: string; shipped: boolean; stars: number; started: boolean; earnedXp: number;
}
export interface SprintSummary {
  id: string; number: number; title: string; goal: string; unlocked: boolean;
  board: { questions: number; answered: number; right: number }; quests: QuestSummary[];
}
export interface Badge { id: string; title: string; how: string; earnedAt?: string | null }
export interface Skill { id: string; title: string; from: string; stars: number; maxStars: number; tickets: string[] }
export interface Rank { title: string; xp: number }
export interface Game {
  player: string; xp: number; rank: string; rankXp: number; nextRank: string | null; nextRankXp: number | null; unlockAll: boolean;
  sprints: SprintSummary[]; badges: Badge[]; skills: Skill[]; ranks: Rank[]; unlocks: string[]; components: Record<string, string>;
  clients: number; shipped: number; total: number; version: string; database: string;
}

export interface Tool { name: string; note: string; code?: string | null }
export interface Wingman {
  say: string; code: string | null; options: string[]; chosen: number | null; answer: number | null; right: boolean; explain: string | null; good: boolean | null;
}
export interface Review {
  author: string; description: string; total: number; found: { line: number; title: string; explain: string }[]; wrong: number[];
}
export interface Quest {
  id: string; number: number; sprint: string; title: string; kind: QuestKind; file: string; language: string; service: string; xp: number; type: string;
  from: string; story: string; criteria: string[]; toolbox: Tool[]; learn: string; tech: string[]; unlocks: string; unlockText: string; starter: string;
  code: string; shipped: boolean; shippedCode: string | null; stars: number; hints: string[]; hintCount: number; solutionSeen: boolean; hasSolution: boolean;
  hasWingman: boolean; wingman: Wingman | null; review: Review | null;
}

export interface CodeIssue { severity: string; source: string; code: string; message: string; line: number; column: number; endLine: number; endColumn: number }
export interface Exchange { caller: string; method: string; path: string; requestBody: string | null; status: number; responseBody: string }
export interface TestOutcome {
  name: string; kind: string; passed: boolean; bonus: boolean; message: string | null; ms: number; exchanges: Exchange[]; logs: string[];
}
export interface QueryRun { columns: string[]; rows: unknown[][]; plan: string[]; ms: number; work: number; scannedRows: number }
export interface Fact { label: string; value: string; before: string | null }
export interface CheckResult { passed: boolean; issues: CodeIssue[]; tests: TestOutcome[]; query?: QueryRun | null; baseline?: QueryRun | null; facts?: Fact[] | null }

export type StageStatus = 'waiting' | 'running' | 'passed' | 'failed' | 'skipped';
export interface Stage { name: string; status: StageStatus; detail: string | null; seconds: number }
export interface PipelineUpdate { quest: string; stages: Stage[]; canaryPercent: number }
export interface Award {
  xp: number; stars: number; previousStars: number; first: boolean; unlockText: string; unlocks: string; badges: Badge[]; promotion: string | null; nextSprint: string | null;
}
export interface ReleaseResult { shipped: boolean; stages: Stage[]; checks: CheckResult; regression: TestOutcome[]; award: Award | null; badge: Badge | null }
export interface BrowserCheck { name: string; passed: boolean; bonus: boolean; message: string | null }

export interface Pulse { id: string; at: string; service: string; method: string; path: string; status: number; ms: number; caller: string | null; targets: string[]; version: string }
export interface SystemEvent { system: string; title: string; detail: string; at: string }
export interface MetricPoint { at: string; requests: number; failures: number; p95: number }
export interface Heartbeat {
  pulses: Pulse[]; events: SystemEvent[]; metric: MetricPoint; requests: number; failures: number; p95: number; version: string; canary: string | null; canaryWeight: number;
}
export interface LoadPoint { second: number; requests: number; failures: number; polite: number; p95: number; phase: string }
export interface LoadReport { passed: boolean; tests: TestOutcome[]; facts: Fact[]; points: LoadPoint[] }

export type Fault = 'Healthy' | 'Slow' | 'Flaky' | 'Down';
export interface ServiceHealth { id: string; kind: 'service' | 'system'; shipped: boolean; requests: number; failures: number; p95: number; fault: Fault | null }
export interface Deployment { build: number; quest: string; title: string; image: string; at: string; status: string; seconds: number; note: string | null }
export interface LogEntry { at: string; level: string; category: string; message: string; template: string | null; properties: Record<string, string | null>; exception: string | null; traceId: string | null }
export interface Ops {
  version: string; startedAt: string; database: string; canary: { version: string; weight: number } | null; requests: number; failures: number; p95: number;
  pods: { name: string; version: string }[]; services: ServiceHealth[]; series: MetricPoint[]; deployments: Deployment[]; logs: LogEntry[];
}
export interface TraceRow { id: string; at: string; service: string; method: string; path: string; status: number; ms: number; caller: string | null; error: string | null; spans: number }
export interface TraceSpan { kind: string; name: string; target: string; startMs: number; durationMs: number; failed: boolean; detail: string | null }
export interface Trace { traceId: string; method: string; path: string; status: number; ms: number; at: string; caller: string | null; spans: TraceSpan[]; error: string | null; version: string }
export interface RouteRow { method: string; pattern: string; module: string; requiresSignIn: boolean; ticket: string; service: string }

export interface BoardQuestion { ask: string; options: string[]; tech: string; chosen: number | null; answer: number | null; explain: string | null }
export interface ArchitectureBoard { id: string; title: string; questions: BoardQuestion[] }
