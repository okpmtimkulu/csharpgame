import type * as Monaco from 'monaco-editor';
import { Component, DestroyRef, ElementRef, HostListener, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, explain } from '../core/api';
import { BrowserChecks, toChecks } from '../core/browser-checks';
import { EditorService } from '../core/editor';
import { Live } from '../core/live';
import { Award, Badge, CheckResult, CodeIssue, LoadReport, PipelineUpdate, Quest, ReleaseResult, Review, TestOutcome, Wingman } from '../core/models';
import { Chart } from '../ui/chart';
import { Icon, Stars } from '../ui/icon';
import { Findings, Pipeline, Tests } from '../ui/results';

/** One ticket: what is asked, the code, and what the pipeline says about it. */
@Component({
  selector: 'gl-workbench',
  imports: [RouterLink, Icon, Stars, Pipeline, Findings, Tests, Chart],
  template: `
    @if (problem()) { <div class="stop"><h1>This ticket cannot be opened</h1><p>{{ problem() }}</p><a class="btn" routerLink="/">Back to the board</a></div> }
    @if (quest(); as q) {
      <section class="brief scroll">
        <p class="crumb"><a routerLink="/">Board</a><span class="num">Ticket {{ q.number }}</span>@if (q.type === 'incident') { <b>Incident</b> }</p>
        <h1>{{ q.title }}</h1>
        <p class="from">{{ q.from }}@if (q.shipped) { <gl-stars [value]="q.stars"/> }</p>
        <p class="story">{{ q.story }}</p>

        <h2>Done when</h2>
        <ul class="criteria">@for (c of q.criteria; track c) { <li>{{ c }}</li> }</ul>

        @if (q.toolbox.length) {
          <h2>Useful here</h2>
          @for (t of q.toolbox; track t.name) { <details><summary><code>{{ t.name }}</code></summary><p>{{ t.note }}</p>@if (t.code) { <pre>{{ t.code }}</pre> }</details> }
        }

        @if (q.hintCount || q.hasWingman || q.hasSolution) {
          <h2>Stuck?</h2>
          @for (h of q.hints; track h) { <p class="hint">{{ h }}</p> }
          <div class="help">
            @if (q.hints.length < q.hintCount) { <button class="btn small" type="button" (click)="hint()"><gl-icon name="bulb"/>Hint {{ q.hints.length + 1 }} of {{ q.hintCount }}</button> }
            @if (q.hasWingman && !q.wingman) { <button class="btn small" type="button" (click)="askWingman()"><gl-icon name="wing"/>Ask Wingman</button> }
            @if (q.hasSolution) { <button class="btn small quiet" type="button" (click)="solution()">{{ sure() ? 'Yes, show it' : 'Show the solution' }}</button> }
          </div>
          @if (sure()) { <p class="muted small">{{ q.shipped ? 'You have shipped this already, so it costs nothing.' : 'You can still ship the ticket, for one star and half the XP.' }}</p> }
        }

        @if (q.wingman; as w) {
          <section class="wingman">
            <h3><gl-icon name="wing" [solid]="true"/>Wingman suggests</h3>
            <p>{{ w.say }}</p>
            @if (w.code) { <pre>{{ w.code }}</pre><button class="btn small" type="button" (click)="use(w.code)">Put it in the editor</button> }
            <p class="ask">Your AI pair programmer sounds sure of itself. Is it right?</p>
            @for (o of w.options; track o; let i = $index) {
              <button class="option" type="button" [disabled]="w.chosen !== null" [class.right]="w.answer === i" [class.wrong]="w.chosen === i && w.answer !== i" (click)="judge(i)">{{ o }}</button>
            }
            @if (w.explain) { <p class="verdict"><b>{{ w.right ? 'Good call, 25 XP.' : 'Not this time.' }}</b> {{ w.explain }}</p> }
          </section>
        }

        @if (q.shipped && q.learn) { <h2>Why it matters</h2><p class="story">{{ q.learn }}</p> }
      </section>

      <section class="work">
        @if (q.kind === 'loadtest') {
          <div class="load scroll">
            <h2>Open the doors</h2>
            <p class="muted">Twenty-four clients use everything you built, as fast as it answers, for thirty seconds. Halfway through, the CRM goes down.</p>
            <button class="btn go" type="button" [disabled]="busy()" (click)="loadTest()"><gl-icon name="play" [solid]="true"/>{{ busy() ? live.load().at(-1)?.phase ?? 'Opening' : 'Start Black Friday' }}</button>
            @if (live.load().length) {
              <div class="time"><i [style.width.%]="live.load().length / 30 * 100"></i></div>
              <gl-chart title="Requests a second" [points]="perSecond()"/>
              <gl-chart title="95th percentile" unit=" ms" color="var(--mark-2)" [points]="latency()" [limit]="500"/>
              <p class="num muted">{{ total('requests') }} requests, {{ total('failures') }} failures, {{ total('polite') }} polite refusals while the CRM was down</p>
            }
            @if (report(); as r) { <h2>{{ r.passed ? 'The bank is live.' : 'Not yet' }}</h2><gl-tests [tests]="r.tests"/> }
          </div>
        } @else {
          <div class="bar">
            <code>{{ q.file }}</code>
            <span class="muted saved" role="status">{{ saved() }}</span>
            @if (q.kind !== 'review') {
              <button class="btn quiet small" type="button" (click)="use(q.starter)" title="Go back to the code this ticket started with"><gl-icon name="reset"/>Start over</button>
              <button class="btn" type="button" [disabled]="busy() || !ready()" (click)="check()" title="Ctrl+Enter"><gl-icon name="play" [solid]="true"/>Run tests</button>
              <button class="btn go" type="button" [disabled]="busy() || !ready()" (click)="ship()" title="Ctrl+Shift+Enter"><gl-icon name="bolt" [solid]="true"/>Ship it</button>
            } @else { <b class="num">{{ review()?.found?.length }} of {{ review()?.total }} found</b> }
          </div>
          @if (q.kind === 'review') { <p class="pr"><b>{{ review()?.author }}</b> {{ review()?.description }} <span class="muted">Click a line that worries you.</span></p> }
          <div #editor class="editor" aria-label="Code editor"></div>
          <div class="output scroll" [class.tall]="hasOutput()">
            @if (q.kind === 'web') { <div class="preview"><button class="btn quiet small" type="button" (click)="wide.set(!wide())">{{ wide() ? 'Show it as on a phone' : 'Show it as on a wide screen' }}</button><div class="window" [class.wide]="wide()"><iframe title="Your page" sandbox="" [srcdoc]="safePreview()"></iframe></div></div> }
            @if (pipeline(); as p) { <gl-pipeline [update]="p"/> }
            @if (verdict()) { <p class="headline" [class.good]="passed()" role="status">{{ verdict() }}</p> }
            <gl-findings [result]="result()" (goto)="jump($event)"/>
            @if (regression().length) { <h3>Tests of older tickets</h3><gl-tests [tests]="regression()"/> }
            @for (f of review()?.found; track f.line) { <div class="finding"><b>Line {{ f.line }}: {{ f.title }}</b><p>{{ f.explain }}</p></div> }
            @if (!hasOutput() && q.kind !== 'review') { <p class="muted idle">{{ busy() ? 'Working on it…' : 'Run the tests as often as you like. Shipping sends the code through the whole pipeline, and into the live bank.' }}</p> }
          </div>
        }
      </section>
    }`,
  styles: `
    :host { display: grid; grid-template-columns: minmax(280px, 340px) minmax(0, 1fr); height: 100%; min-height: 0; }
    .stop { grid-column: 1 / -1; display: grid; gap: 1rem; justify-items: start; align-content: start; padding: 3rem 2rem; }
    .brief { padding: 1rem 1.2rem 2rem; border-right: 1px solid var(--slate-6); }
    .crumb { display: flex; align-items: center; gap: .8rem; font-size: .84rem; color: var(--slate-3); }
    .crumb b { padding: .05rem .5rem; border-radius: 4px; background: #7c2d1c; color: #ffe1d8; }
    h1 { font-size: 1.55rem; margin: .7rem 0 .4rem; }
    .from { display: flex; justify-content: space-between; color: var(--slate-3); font-size: .87rem; }
    .story { margin-top: .9rem; color: #dbe5ec; }
    .brief h2 { font-size: .98rem; margin: 1.5rem 0 .5rem; }
    .criteria li { position: relative; padding: .28rem 0 .28rem 1.2rem; font-size: .92rem; line-height: 1.42; overflow-wrap: anywhere; }
    .criteria li::before { content: ''; position: absolute; left: .1rem; top: .72rem; width: 7px; height: 7px; border-radius: 2px; background: var(--rufous); }
    details { border-top: 1px solid var(--slate-7); font-size: .9rem; } details:last-of-type { border-bottom: 1px solid var(--slate-7); }
    summary { padding: .45rem 0; cursor: pointer; overflow-wrap: anywhere; } summary code { color: #8cc4ea; font-size: .84rem; }
    details p { padding-bottom: .6rem; color: #c8d5de; }
    .brief pre { margin: 0 0 .7rem; padding: .7rem .8rem; border-radius: var(--r); background: var(--slate-8); overflow-x: auto; font-size: .8rem; line-height: 1.5; }
    .hint { margin-bottom: .6rem; padding: .6rem .8rem; border-radius: var(--r); background: var(--slate-7); font-size: .9rem; }
    .help { display: flex; flex-wrap: wrap; gap: .4rem; } .small { font-size: .85rem; } p.small { margin-top: .5rem; }
    .wingman { margin-top: 1.2rem; padding: 1rem; border-radius: 10px; background: #2f3f33; } .wingman h3 { display: flex; gap: .5rem; align-items: center; margin-bottom: .5rem; }
    .wingman > p { font-size: .9rem; } .wingman pre { margin: .7rem 0; background: #1c2820; max-height: 260px; } .ask { margin: .9rem 0 .5rem; font-weight: 600; }
    .option { display: block; width: 100%; margin-bottom: .35rem; padding: .5rem .7rem; border: 1px solid #5b7362; border-radius: var(--r); background: none; text-align: left; font-size: .87rem; line-height: 1.35; }
    .option:hover:not(:disabled) { background: #3c5142; } .option:disabled { cursor: default; } .option.right { border-color: var(--good); background: #1f4d38; } .option.wrong { border-color: var(--bad); background: #552b24; }
    .verdict { margin-top: .6rem; }
    .work { display: flex; flex-direction: column; min-width: 0; min-height: 0; }
    .bar { display: flex; align-items: center; gap: .6rem; padding: .55rem .9rem; background: var(--slate-8); } .bar code { font-weight: 600; } .saved { margin-right: auto; font-size: .82rem; }
    .pr { padding: .6rem .9rem; border-top: 1px solid var(--slate-6); background: var(--slate-8); font-size: .9rem; }
    .editor { flex: 1 1 0; min-height: 200px; background: #151d24; }
    .output { flex: 0 1 auto; max-height: 34%; padding: .7rem .9rem 1rem; border-top: 1px solid var(--slate-6); background: var(--slate-8); } .output.tall { flex-basis: 46%; max-height: 52%; }
    .idle { font-size: .9rem; }
    .headline { margin: .8rem 0 .4rem; font-size: 1.08rem; font-weight: 700; font-stretch: 112%; color: #ffb9ac; } .headline.good { color: #8fdcb7; }
    .output h3 { margin: 1.1rem 0 .4rem; }
    .finding { padding: .6rem 0; border-bottom: 1px solid var(--slate-7); font-size: .92rem; } .finding p { color: #c8d5de; }
    .load { padding: 1.4rem 1.6rem 2rem; display: grid; gap: 1rem; align-content: start; justify-items: start; } .load > gl-chart, .load > gl-tests, .time { width: 100%; }
    .time { height: 6px; border-radius: 3px; background: var(--slate-6); overflow: hidden; } .time i { display: block; height: 100%; background: var(--yellow); transition: width 1s linear; }
    .preview { display: grid; gap: .4rem; justify-items: center; margin-bottom: .8rem; }
    .window { --w: 360; width: 252px; height: 210px; overflow: hidden; border-radius: 8px; background: #fff; } .window iframe { width: 360px; height: 300px; border: 0; transform: scale(.7); transform-origin: 0 0; }
    .window.wide { width: 100%; max-width: 560px; height: 260px; } .window.wide iframe { width: 1400px; height: 650px; transform: scale(.4); }
    :host ::ng-deep .found-line { background: rgb(88 185 138 / .22); } :host ::ng-deep .wrong-line { background: rgb(239 106 88 / .13); }
    @media (max-width: 860px) { :host { grid-template-columns: minmax(0, 1fr); height: auto; } .brief { border: 0; } .work { height: 85vh; } .bar { flex-wrap: wrap; } }
  `,
})
export class WorkbenchPage {
  readonly id = input.required<string>();

  protected readonly live = inject(Live);
  private readonly api = inject(Api);
  private readonly editors = inject(EditorService);
  private readonly browser = inject(BrowserChecks);
  private readonly holder = viewChild<ElementRef<HTMLElement>>('editor');

  protected readonly quest = signal<Quest | null>(null);
  protected readonly problem = signal('');
  protected readonly busy = signal(false);
  protected readonly ready = signal(false);
  protected readonly saved = signal('');
  protected readonly sure = signal(false);
  protected readonly result = signal<CheckResult | null>(null);
  protected readonly pipeline = signal<PipelineUpdate | null>(null);
  protected readonly regression = signal<TestOutcome[]>([]);
  protected readonly verdict = signal('');
  protected readonly passed = signal(false);
  protected readonly report = signal<LoadReport | null>(null);
  protected readonly review = computed(() => this.quest()?.review ?? null);
  protected readonly hasOutput = computed(() => !!(this.result() || this.pipeline() || this.verdict() || this.review()?.found.length || this.quest()?.kind === 'web'));
  protected readonly wide = signal(false);
  protected readonly safePreview = signal('');

  protected readonly perSecond = computed(() => this.live.load().map(p => ({ label: `Second ${p.second}, ${p.phase}`, value: p.requests })));
  protected readonly latency = computed(() => this.live.load().map(p => ({ label: `Second ${p.second}, ${p.phase}`, value: p.p95 })));

  private monaco?: typeof Monaco;
  private editor?: Monaco.editor.IStandaloneCodeEditor;
  private lines?: Monaco.editor.IEditorDecorationsCollection;
  private timer?: ReturnType<typeof setTimeout>;
  private unsaved = false;
  private turn = 0;

  constructor() {
    effect(() => { const id = this.id(); untracked(() => void this.open(id)); });
    effect(() => {
      const holder = this.holder()?.nativeElement;
      const quest = this.quest();
      untracked(() => { if (holder && quest && this.editor?.getContainerDomNode() !== holder) void this.show(holder, quest); });
    });
    effect(() => { const update = this.live.pipeline(); if (update && update.quest === untracked(this.id) && untracked(this.busy)) this.pipeline.set(update); });
    inject(DestroyRef).onDestroy(() => { this.save(); this.close(); });
  }

  @HostListener('window:keydown', ['$event'])
  protected keys(event: KeyboardEvent) {
    if (!(event.ctrlKey || event.metaKey) || event.key !== 'Enter' || this.quest()?.kind === 'review' || this.quest()?.kind === 'loadtest') return;
    event.preventDefault();
    event.stopPropagation();
    void (event.shiftKey ? this.ship() : this.check());
  }

  @HostListener('window:beforeunload')
  protected leaving() { this.save(); }

  private async open(id: string) {
    this.save();
    const turn = ++this.turn;
    this.close();
    this.quest.set(null);
    this.problem.set(''); this.verdict.set(''); this.saved.set('');
    this.result.set(null); this.pipeline.set(null); this.regression.set([]); this.report.set(null); this.sure.set(false);
    this.live.load.set([]);
    try {
      const quest = await this.api.get<Quest>(`quests/${id}`);
      if (turn === this.turn) this.quest.set(quest);
    } catch (e) { if (turn === this.turn) this.problem.set(explain(e)); }
  }

  private close() {
    clearTimeout(this.timer);
    this.ready.set(false);
    this.editor?.getModel()?.dispose();
    this.editor?.dispose();
    this.editor = this.lines = undefined;
    this.unsaved = false;
  }

  private async show(holder: HTMLElement, quest: Quest) {
    try {
      const monaco = (this.monaco = await this.editors.load());
      if (this.quest() !== quest || this.editor) return;
      const uri = monaco.Uri.parse(`file:///${quest.id}/${quest.file}`);
      monaco.editor.getModel(uri)?.dispose();
      const model = monaco.editor.createModel(quest.code, quest.language, uri);
      const reading = quest.kind === 'review';
      this.editor = monaco.editor.create(holder, {
        model, theme: 'kestrel', automaticLayout: true, readOnly: reading, fontFamily: '"JetBrains Mono Variable", monospace', fontSize: 13.5, lineHeight: 21, fontLigatures: false,
        minimap: { enabled: false }, scrollBeyondLastLine: false, padding: { top: 12, bottom: 12 }, tabSize: quest.language === 'csharp' || quest.language === 'sql' || quest.language === 'dockerfile' ? 4 : 2, insertSpaces: true,
        renderLineHighlight: reading ? 'none' : 'line', lineNumbersMinChars: 3, wordWrap: quest.language === 'html' ? 'on' : 'off', fixedOverflowWidgets: true, quickSuggestions: { strings: quest.language !== 'csharp', other: true, comments: false },
        ariaLabel: `${quest.file}, ${quest.title}`,
      });
      if (reading) {
        this.editor.onMouseDown(e => { const line = e.target.position?.lineNumber; if (line && model.getLineContent(line).trim()) void this.point(line); });
        this.colour();
      } else {
        model.onDidChangeContent(() => { this.unsaved = true; this.saved.set('Not saved yet'); clearTimeout(this.timer); this.timer = setTimeout(() => void this.settle(), 650); });
        void this.look();
      }
      this.preview();
      this.ready.set(true);
      if (!reading) this.editor.focus();
    } catch (e) { this.verdict.set(explain(e)); }
  }

  private code() { return this.editor?.getModel()?.getValue() ?? this.quest()?.code ?? ''; }
  private preview() { if (this.quest()?.kind === 'web') this.safePreview.set(this.code()); }

  private async settle() { this.save(); this.preview(); await this.look(); }

  private save() {
    const quest = this.quest();
    if (!quest || !this.unsaved) return;
    this.unsaved = false;
    this.api.put(`quests/${quest.id}/draft`, { code: this.code() }).then(() => { if (!this.unsaved) this.saved.set('Saved'); }).catch(() => { this.unsaved = true; this.saved.set('Could not be saved'); });
  }

  /** Underlines mistakes while the player types. */
  private async look() {
    const quest = this.quest();
    const model = this.editor?.getModel();
    if (!quest || !model || !this.monaco || quest.kind !== 'csharp') return;
    const version = model.getVersionId();
    const issues = await this.api.post<CodeIssue[]>('code/analyze', { code: model.getValue() }).catch(() => []);
    if (!model.isDisposed() && model.getVersionId() === version) this.editors.mark(this.monaco, model, issues);
  }

  protected use(code: string) {
    const model = this.editor?.getModel();
    if (!model) return;
    // An edit rather than a new value, so that undo brings the old code back.
    this.editor!.pushUndoStop();
    this.editor!.executeEdits('studio', [{ range: model.getFullModelRange(), text: code }]);
    this.editor!.pushUndoStop();
    this.editor!.focus();
  }

  protected jump(issue: CodeIssue) {
    this.editor?.revealLineInCenter(issue.line);
    this.editor?.setPosition({ lineNumber: issue.line, column: issue.column });
    this.editor?.focus();
  }

  /** For the front end tickets, the tests run right here, in the browser. */
  private async inBrowser(quest: Quest): Promise<{ result: CheckResult; script: string }> {
    if (quest.kind === 'web') {
      const tests = await this.browser.website(this.code());
      return { script: '', result: { passed: tests.every(t => t.passed || t.bonus), issues: [], tests } };
    }
    const model = this.editor!.getModel()!;
    const { script, issues } = await this.editors.build(model);
    this.editors.mark(this.monaco!, model, issues);
    if (issues.length) return { script, result: { passed: false, issues, tests: [] } };
    try {
      const tests = await this.browser.angular(quest.id, script);
      return { script, result: { passed: tests.every(t => t.passed || t.bonus), issues: [], tests } };
    } catch (e) {
      return { script, result: { passed: false, issues: [{ severity: 'error', source: 'angular', code: 'NG', message: e instanceof Error ? e.message : String(e), line: 1, column: 1, endLine: 1, endColumn: 2 }], tests: [] } };
    }
  }

  protected async check() {
    const quest = this.quest();
    if (!quest || this.busy() || !this.ready()) return;
    this.busy.set(true);
    this.pipeline.set(null); this.regression.set([]); this.verdict.set(''); this.result.set(null);
    try {
      const result = quest.kind === 'angular' || quest.kind === 'web' ? (await this.inBrowser(quest)).result : await this.api.post<CheckResult>(`quests/${quest.id}/check`, { code: this.code() });
      if (quest.kind === 'angular' || quest.kind === 'web') this.save();
      this.unsaved = false; this.saved.set('Saved');
      this.present(quest, result);
    } catch (e) { this.verdict.set(explain(e)); this.passed.set(false); } finally { this.busy.set(false); }
  }

  private present(quest: Quest, result: CheckResult) {
    if (quest !== this.quest()) return;
    this.result.set(result);
    this.passed.set(result.passed);
    const failed = result.tests.filter(t => !t.passed && !t.bonus).length;
    const extra = result.tests.filter(t => !t.passed && t.bonus).length;
    const errors = result.issues.filter(i => i.severity.toLowerCase() === 'error').length;
    this.verdict.set(
      errors ? `${errors} ${errors === 1 ? 'mistake stops' : 'mistakes stop'} the build`
      : failed ? `${failed} of ${result.tests.filter(t => !t.bonus).length} tests failed`
      : !result.passed ? 'Not ready yet'
      : extra ? 'All tests pass. There is an extra check left for the third star.'
      : 'All tests pass. Ship it.');
    if (quest.kind === 'csharp' && this.monaco && this.editor) this.editors.mark(this.monaco, this.editor.getModel()!, result.issues);
  }

  protected async ship() {
    const quest = this.quest();
    if (!quest || this.busy() || !this.ready()) return;
    this.busy.set(true);
    this.pipeline.set(null); this.regression.set([]); this.verdict.set(''); this.result.set(null);
    try {
      let script: string | undefined;
      let tests: TestOutcome[] | undefined;
      if (quest.kind === 'angular' || quest.kind === 'web') {
        const local = await this.inBrowser(quest);
        if (local.result.issues.length) { this.present(quest, local.result); return; }
        script = local.script; tests = local.result.tests;
      }
      const release = await this.api.post<ReleaseResult>(`quests/${quest.id}/ship`, { code: this.code(), script, checks: tests && toChecks(tests) });
      this.unsaved = false; this.saved.set('Saved');
      if (quest !== this.quest()) { if (release.award) this.live.celebrate(release.award, quest); return; }
      this.pipeline.set({ quest: quest.id, stages: release.stages, canaryPercent: 0 });
      this.present(quest, tests ? { ...release.checks, tests } : release.checks);
      this.passed.set(release.shipped);
      const stopped = release.stages.find(s => s.status === 'failed');
      if (stopped && this.result()?.passed) this.verdict.set(`${stopped.name} stopped the release`);
      if (release.shipped) this.verdict.set(release.stages.at(-1)?.detail || 'It is live');
      this.regression.set(release.regression.filter(t => !t.passed));
      this.live.badge(release.badge);
      if (release.award) await this.finish(quest, release.award);
    } catch (e) { this.verdict.set(explain(e)); this.passed.set(false); } finally { this.busy.set(false); }
  }

  private async finish(quest: Quest, award: Award) {
    await this.live.refresh();
    this.quest.update(q => q && { ...q, shipped: true, stars: Math.max(q.stars, award.stars) });
    this.live.celebrate(award, quest);
  }

  protected async hint() { const q = this.quest(); if (q) { const hints = await this.api.post<string[]>(`quests/${q.id}/hint`); this.quest.update(x => x && { ...x, hints }); } }
  protected async askWingman() { const q = this.quest(); if (q) { const wingman = await this.api.post<Wingman>(`quests/${q.id}/wingman`); this.quest.update(x => x && { ...x, wingman }); } }

  protected async judge(answer: number) {
    const q = this.quest();
    if (!q) return;
    const reply = await this.api.post<{ wingman: Wingman; badges: Badge[] }>(`quests/${q.id}/wingman/answer`, { answer });
    this.quest.update(x => x && { ...x, wingman: reply.wingman });
    reply.badges.forEach(b => this.live.badge(b));
  }

  protected async solution() {
    const q = this.quest();
    if (!q) return;
    if (!this.sure()) { this.sure.set(true); return; }
    this.sure.set(false);
    this.use((await this.api.post<{ code: string }>(`quests/${q.id}/solution`)).code);
  }

  private async point(line: number) {
    const q = this.quest();
    if (!q?.review || q.review.found.some(f => f.line === line) || q.review.wrong.includes(line) || q.review.found.length === q.review.total) return;
    const reply = await this.api.post<{ hit: boolean; review: Review; award: Award | null }>(`quests/${q.id}/review`, { line });
    this.quest.update(x => x && { ...x, review: reply.review });
    this.colour();
    if (!reply.hit) this.live.toast('Nothing wrong there', 'That line does what it should. A wrong click costs a star.', 'problem');
    if (reply.award) await this.finish(q, reply.award);
  }

  private colour() {
    const review = this.quest()?.review;
    if (!review || !this.editor) return;
    const line = (n: number, className: string) => ({ range: { startLineNumber: n, endLineNumber: n, startColumn: 1, endColumn: 1 }, options: { isWholeLine: true, className } });
    this.lines ??= this.editor.createDecorationsCollection();
    this.lines.set([...review.found.map(f => line(f.line, 'found-line')), ...review.wrong.map(n => line(n, 'wrong-line'))]);
  }

  protected total(key: 'requests' | 'failures' | 'polite') { return this.live.load().reduce((sum, p) => sum + p[key], 0).toLocaleString('en-ZA'); }

  protected async loadTest() {
    const q = this.quest();
    if (!q) return;
    this.busy.set(true);
    this.report.set(null);
    this.live.load.set([]);
    try {
      const reply = await this.api.post<{ report: LoadReport; award: Award | null }>(`quests/${q.id}/load-test`);
      this.report.set(reply.report);
      if (reply.award) await this.finish(q, reply.award);
    } catch (e) { this.live.toast('The test did not run', explain(e), 'problem'); } finally { this.busy.set(false); }
  }
}
