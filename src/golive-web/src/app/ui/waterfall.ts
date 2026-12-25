import { Component, computed, input } from '@angular/core';
import { ms } from '../core/format';
import { Trace, TraceSpan } from '../core/models';
import { serviceName } from '../core/format';

const colors: Record<string, string> = { sql: 'var(--mark-1)', http: 'var(--mark-2)' };

/** Where the time of one request went. */
@Component({
  selector: 'gl-waterfall',
  template: `
    @if (trace(); as t) {
      <header><code>{{ t.method }} {{ t.path }}</code><b [class.fail]="t.status >= 400">{{ t.status }}</b><span class="num">{{ ms(t.ms) }}</span><span>{{ t.caller ?? 'not signed in' }}</span></header>
      <ul>
        <li class="whole"><span>The whole request</span><i><b style="left:0;width:100%;background:var(--slate-5)"></b></i><small class="num">{{ ms(t.ms) }}</small></li>
        @for (s of t.spans; track $index) {
          <li [title]="s.detail ?? s.name"><span>{{ name(s) }}<code>{{ (s.kind === 'sql' && s.detail) || s.name }}</code></span><i><b [style.left.%]="at(s)" [style.width.%]="wide(s)" [style.background]="color(s)"></b></i><small class="num" [class.fail]="s.failed">{{ s.failed ? 'failed, ' : '' }}{{ ms(s.durationMs) }}</small></li>
        }
      </ul>
      <p class="key"><i style="background:var(--mark-1)"></i>Database<i style="background:var(--mark-2)"></i>Other systems<i style="background:var(--mark-3)"></i>Messages and work in the background</p>
      @if (repeated() > 3) { <p class="note">{{ repeated() }} times the same query in one request. That is the N+1 pattern: one query for the list, and one more for every row.</p> }
      @if (t.error) { <p class="note">{{ t.error }}</p> }
    }`,
  styles: `
    header { display: flex; flex-wrap: wrap; gap: .3rem 1rem; align-items: baseline; margin-bottom: .6rem; font-size: .88rem; color: var(--slate-3); }
    header code { color: var(--mist); font-size: .9rem; overflow-wrap: anywhere; } header b { color: var(--good); } .fail { color: var(--bad) !important; }
    li { display: grid; grid-template-columns: minmax(150px, 38%) 1fr 92px; gap: .8rem; align-items: center; padding: .3rem 0; border-top: 1px solid var(--slate-7); font-size: .85rem; }
    li > span { min-width: 0; } li code { display: block; color: var(--slate-3); font-size: .74rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    li > i { position: relative; height: 12px; } li > i b { position: absolute; top: 1px; height: 10px; min-width: 3px; border-radius: 2px; }
    li small { text-align: right; color: var(--slate-3); }
    .key { display: flex; flex-wrap: wrap; align-items: center; gap: .35rem; margin-top: .7rem; font-size: .78rem; color: var(--slate-3); } .key i { width: 10px; height: 10px; border-radius: 2px; } .key i:not(:first-child) { margin-left: .8rem; }
    .note { margin-top: .7rem; padding: .6rem .8rem; background: #4a2a25; border-radius: var(--r); font-size: .88rem; }
  `,
})
export class Waterfall {
  readonly trace = input.required<Trace | null>();
  protected readonly ms = ms;
  protected readonly repeated = computed(() => {
    const groups = new Map<string, number>();
    for (const s of this.trace()?.spans ?? []) if (s.kind === 'sql' && s.detail) groups.set(s.detail, (groups.get(s.detail) ?? 0) + 1);
    return Math.max(0, ...groups.values());
  });
  protected name(s: TraceSpan) { return s.kind === 'sql' ? 'Database' : serviceName(s.target); }
  protected color(s: TraceSpan) { return colors[s.kind] ?? 'var(--mark-3)'; }
  protected at(s: TraceSpan) { return Math.min(99, (s.startMs / Math.max(1, this.trace()!.ms)) * 100); }
  protected wide(s: TraceSpan) { return Math.min(100 - this.at(s), (s.durationMs / Math.max(1, this.trace()!.ms)) * 100); }
}
