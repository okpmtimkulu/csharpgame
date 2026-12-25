import { Component, computed, input, output } from '@angular/core';
import { ms, pretty } from '../core/format';
import { CheckResult, CodeIssue, PipelineUpdate, TestOutcome } from '../core/models';
import { Icon } from './icon';

/** The stages of a release, as they happen. */
@Component({
  selector: 'gl-pipeline',
  imports: [Icon],
  template: `
    <ol>
      @for (s of update().stages; track s.name) {
        <li [class]="s.status">
          <span class="mark">@switch (s.status) { @case ('passed') { <gl-icon name="check"/> } @case ('failed') { <gl-icon name="cross"/> } @case ('running') { <i></i> } @case ('skipped') { – } }</span>
          <b>{{ s.name }}</b><small>{{ s.status === 'waiting' ? 'Waiting' : s.detail || (s.status === 'running' ? 'Running' : '') }}</small>
        </li>
      }
    </ol>
    @if (update().canaryPercent > 0) {
      <div class="canary" role="img" [attr.aria-label]="update().canaryPercent + ' percent of clients use the new version'"><i [style.width.%]="update().canaryPercent"></i><span>{{ update().canaryPercent }}% of clients on the new version</span></div>
    }`,
  styles: `
    ol { display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); gap: 2px; }
    li { display: grid; grid-template-columns: auto 1fr; gap: 0 .5rem; align-content: start; padding: .55rem .65rem; background: var(--slate-7); border-top: 3px solid var(--slate-5); min-width: 0; }
    li.passed { border-color: var(--good); } li.failed { border-color: var(--bad); background: #4a2a25; } li.running { border-color: var(--yellow); }
    li.waiting { color: var(--slate-3); }
    b { font-size: .86rem; font-weight: 640; }
    small { grid-column: 2; font-size: .75rem; line-height: 1.3; color: var(--slate-3); overflow-wrap: anywhere; }
    li.failed small { color: #f7cfc5; }
    .mark { width: 1.1rem; height: 1.3rem; display: grid; place-items: center; }
    .passed .mark { color: var(--good); } .failed .mark { color: var(--bad); }
    .mark i { width: 12px; height: 12px; border: 2px solid var(--yellow); border-right-color: transparent; border-radius: 50%; animation: turn .8s linear infinite; }
    @keyframes turn { to { transform: rotate(1turn); } }
    .canary { position: relative; height: 26px; margin-top: 2px; background: var(--slate-7); overflow: hidden; }
    .canary i { position: absolute; inset: 0 auto 0 0; background: var(--rufous-deep); transition: width .6s; }
    .canary span { position: relative; padding-left: .7rem; font-size: .8rem; line-height: 26px; font-weight: 600; }
  `,
})
export class Pipeline { readonly update = input.required<PipelineUpdate>(); }

@Component({
  selector: 'gl-tests',
  imports: [Icon],
  template: `
    @for (t of sorted(); track t.name) {
      <details [class.bad]="!t.passed && !t.bonus" [class.extra]="t.bonus" [open]="!t.passed && $first">
        <summary><gl-icon [name]="t.passed ? 'check' : 'cross'"/><span>{{ t.name }}</span>@if (t.bonus) { <em>Extra</em> }<small class="num">{{ t.ms >= 1 ? ms(t.ms) : '' }}</small></summary>
        <div>
          @if (t.message) { <p>{{ t.message }}</p> }
          @for (e of t.exchanges; track $index) {
            <section><header><code>{{ e.method }} {{ e.path }}</code><span>as {{ e.caller }}</span><b [class.fail]="e.status >= 400">{{ e.status || 'no answer' }}</b></header>
              @if (e.requestBody) { <pre>{{ pretty(e.requestBody) }}</pre> } @if (e.responseBody) { <pre class="answer">{{ pretty(e.responseBody) }}</pre> }</section>
          }
          @if (t.logs.length) { <pre class="logs">{{ t.logs.join('\\n') }}</pre> }
          @if (!t.message && !t.exchanges.length && !t.logs.length) { <p class="muted">Passed. This test makes no requests.</p> }
        </div>
      </details>
    }`,
  styles: `
    details { border-bottom: 1px solid var(--slate-7); }
    summary { display: flex; align-items: center; gap: .6rem; padding: .5rem .2rem; cursor: pointer; list-style: none; font-size: .92rem; }
    summary::-webkit-details-marker { display: none; }
    summary:hover { background: var(--slate-7); }
    summary gl-icon { color: var(--good); }
    details.bad summary gl-icon { color: var(--bad); } details.bad summary { font-weight: 600; }
    details.extra:not(.bad) summary gl-icon { color: var(--yellow); }
    summary small { margin-left: auto; color: var(--slate-3); }
    em { padding: 0 .4rem; border-radius: 4px; background: var(--slate-6); font-style: normal; font-size: .75rem; }
    div { padding: 0 .2rem .8rem 1.9rem; display: grid; gap: .6rem; }
    p { color: #dbe5ec; }
    .bad p { padding-left: .8rem; border-left: 3px solid var(--bad); }
    section { background: var(--slate-9); border-radius: var(--r); overflow: hidden; }
    header { display: flex; flex-wrap: wrap; gap: .3rem .8rem; padding: .45rem .8rem; font-size: .85rem; color: var(--slate-3); } header code { color: var(--mist); }
    header b { margin-left: auto; color: var(--good); } header b.fail { color: var(--bad); }
    pre { margin: 0; padding: .55rem .8rem; border-top: 1px solid var(--slate-7); max-height: 210px; overflow: auto; white-space: pre-wrap; overflow-wrap: anywhere; font-size: .8rem; }
    pre.answer { color: #cfe3f1; } .logs { background: var(--slate-9); border: 0; color: var(--slate-3); }
  `,
})
export class Tests {
  readonly tests = input.required<TestOutcome[]>();
  protected readonly ms = ms;
  protected readonly pretty = pretty;
  /** What needs attention comes first. */
  protected readonly sorted = computed(() => [...this.tests()].sort((a, b) => this.weight(a) - this.weight(b)));
  private weight(t: TestOutcome) { return t.passed ? 2 : t.bonus ? 1 : 0; }
}

@Component({
  selector: 'gl-findings',
  imports: [Icon, Tests],
  template: `
    @if (result(); as r) {
      @for (i of r.issues; track $index) {
        <button type="button" class="issue" [class]="i.severity.toLowerCase()" (click)="goto.emit(i)"><gl-icon [name]="i.severity.toLowerCase() === 'error' ? 'cross' : 'eye'"/><span>{{ i.message }}</span><small class="num">{{ i.code }}, line {{ i.line }}</small></button>
      }
      @if (r.facts?.length) {
        <dl>@for (f of r.facts; track f.label) { <div><dt>{{ f.label }}</dt><dd class="num">{{ f.value }}@if (f.before) { <small>was {{ f.before }}</small> }</dd></div> }</dl>
      }
      <gl-tests [tests]="r.tests"/>
      @if (r.query; as q) {
        <h3>What your query returned<small class="num">{{ q.rows.length }} rows in {{ ms(q.ms) }}</small></h3>
        <div class="table"><table class="grid"><thead><tr>@for (c of q.columns; track $index) { <th>{{ c }}</th> }</tr></thead><tbody>@for (row of q.rows.slice(0, 12); track $index) { <tr>@for (cell of row; track $index) { <td>{{ cell ?? 'NULL' }}</td> }</tr> }</tbody></table></div>
        @if (q.plan.length) { <h3>How the database did it</h3><pre>{{ q.plan.join('\\n') }}</pre> }
      }
    }`,
  styles: `
    .issue { display: grid; grid-template-columns: auto 1fr auto; gap: .6rem; align-items: start; width: 100%; padding: .55rem .2rem; border: 0; border-bottom: 1px solid var(--slate-7); background: none; text-align: left; font-size: .92rem; }
    .issue:hover { background: var(--slate-7); }
    .issue gl-icon { color: var(--yellow); margin-top: .1rem; } .issue.error gl-icon { color: var(--bad); } .issue small { color: var(--slate-3); }
    dl { display: grid; grid-template-columns: repeat(auto-fit, minmax(135px, 1fr)); gap: 2px; margin: .6rem 0; }
    dl div { padding: .6rem .8rem; background: var(--slate-7); }
    dt { font-size: .8rem; color: var(--slate-3); } dd { margin: 0; font-size: 1.2rem; font-weight: 700; } dd small { display: block; font-size: .8rem; font-weight: 450; color: var(--slate-3); }
    h3 { display: flex; gap: .7rem; align-items: baseline; margin: 1.1rem 0 .5rem; } h3 small { color: var(--slate-3); font-weight: 450; font-stretch: 100%; }
    .table { overflow: auto; max-height: 260px; } td { white-space: nowrap; font-size: .82rem; }
    pre { margin: 0; padding: .7rem .9rem; background: var(--slate-9); border-radius: var(--r); white-space: pre-wrap; }
  `,
})
export class Findings {
  readonly result = input.required<CheckResult | null>();
  readonly goto = output<CodeIssue>();
  protected readonly ms = ms;
}
