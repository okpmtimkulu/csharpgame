import { Component, DestroyRef, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, explain } from '../core/api';
import { clock, count, day, ms, serviceName } from '../core/format';
import { Live } from '../core/live';
import { Badge, Fault, MetricPoint, Ops, ServiceHealth, Trace, TraceRow } from '../core/models';
import { Chart } from '../ui/chart';
import { Icon } from '../ui/icon';
import { Waterfall } from '../ui/waterfall';

interface Spot { x: number; y: number }

/** The operations room: what runs, how it feels, and buttons to break it. */
@Component({
  selector: 'gl-operations',
  imports: [Chart, Icon, Waterfall, RouterLink],
  template: `
    @if (ops(); as o) {
      <header>
        <div><h1>Operations</h1><p class="muted">Simulated clients use the features you have shipped, all day long.</p></div>
        <dl class="num">
          <div><dt>Live build</dt><dd>{{ o.version }}</dd></div>
          <div><dt>Pods</dt><dd [title]="podNames()">{{ o.pods.length }}</dd></div>
          <div><dt>Last two minutes</dt><dd>{{ count(beat()?.requests ?? o.requests) }} requests</dd></div>
          <div><dt>Failed</dt><dd [class.bad]="failed() > 0">{{ count(failed()) }}</dd></div>
        </dl>
      </header>
      @if (beat()?.canary; as canary) { <p class="canary"><b>Canary {{ canary }}</b> gets {{ beat()?.canaryWeight }}% of the requests. The rest still goes to {{ o.version }}.</p> }

      <div class="map" role="group" aria-label="Service map">
        <svg viewBox="0 0 1000 480" preserveAspectRatio="none" aria-hidden="true">
          @for (s of own(); track s.id) { <line [class.off]="!s.shipped" [attr.x1]="appSpot.x" [attr.y1]="appSpot.y" [attr.x2]="spot(s.id).x" [attr.y2]="spot(s.id).y"/> }
          @for (l of links(); track l.key) { <line class="used" [attr.x1]="l.from.x" [attr.y1]="l.from.y" [attr.x2]="l.to.x" [attr.y2]="l.to.y"/> }
        </svg>
        <div #dots class="dots" aria-hidden="true"></div>
        <span class="node app" [style.left.%]="appSpot.x / 10" [style.top.%]="appSpot.y / 4.8"><gl-icon name="phone"/>The app</span>
        @for (s of own(); track s.id) {
          <span class="node" [class.off]="!s.shipped" [class.hurt]="s.failures > 0" [style.left.%]="spot(s.id).x / 10" [style.top.%]="spot(s.id).y / 4.8" [title]="s.shipped ? 'p95 ' + ms(s.p95) : 'Nothing has shipped here yet'">{{ s.id }}<small class="num">{{ s.shipped ? count(s.requests) + '/min' : 'not yet' }}</small></span>
        }
        <span class="node db" [style.left.%]="spot('bank-db').x / 10" [style.top.%]="spot('bank-db').y / 4.8">Database<small>{{ o.database }}</small></span>
        @for (s of systems(); track s.id) {
          <button type="button" class="node system" [class.on]="target() === s.id" [class.hurt]="s.fault === 'Down'" [class.slow]="s.fault === 'Slow' || s.fault === 'Flaky'" [attr.aria-pressed]="target() === s.id" [style.left.%]="spot(s.id).x / 10" [style.top.%]="spot(s.id).y / 4.8" (click)="target.set(target() === s.id ? '' : s.id)">{{ name(s.id) }}<small class="num">{{ s.fault && s.fault !== 'Healthy' ? s.fault : count(s.requests) + '/min' }}</small></button>
        }
      </div>
      <div class="chaos">
        @if (target()) {
          <b>What happens to {{ name(target()) }}?</b>
          @for (f of faults; track f.mode) { <button class="btn small" type="button" [class.go]="faultOf(target()) === f.mode" [attr.aria-pressed]="faultOf(target()) === f.mode" [title]="f.what" (click)="breakIt(f.mode)">{{ f.mode }}</button> }
          <span class="muted">It recovers by itself after a minute.</span>
        } @else { <span class="muted">Choose an internal system on the right to slow it down or break it, and see how your code copes.</span> }
      </div>

      <div class="charts">
        <gl-chart title="Requests a second" [points]="points('requests')"/>
        <gl-chart title="95th percentile" unit=" ms" color="var(--mark-2)" [points]="points('p95')"/>
        <gl-chart title="Failures a second" color="var(--bad)" [points]="points('failures')"/>
      </div>

      <div class="tabs" role="tablist">
        @for (t of tabs; track t) { <button type="button" role="tab" [attr.aria-selected]="tab() === t" (click)="tab.set(t); refresh()">{{ t }}</button> }
      </div>
      @switch (tab()) {
        @case ('Traces') {
          <div class="split">
            <div class="table scroll" (pointerenter)="reading = true" (pointerleave)="reading = false"><table class="grid"><thead><tr><th>Time</th><th>Request</th><th>Client</th><th class="r">Status</th><th class="r">Took</th></tr></thead><tbody>
              @for (t of traces(); track t.id) { <tr class="pick" [class.on]="trace()?.traceId === t.id" (click)="openTrace(t.id)"><td class="num">{{ clock(t.at) }}</td><td><button type="button"><code>{{ t.method }} {{ t.path }}</code></button></td><td>{{ t.caller }}</td><td class="r" [class.bad]="t.status >= 500">{{ t.status }}</td><td class="r">{{ ms(t.ms) }}</td></tr> }
              @empty { <tr><td colspan="5" class="muted">No requests yet. Ship a ticket, and clients turn up.</td></tr> }
            </tbody></table></div>
            <div class="detail">@if (trace()) { <gl-waterfall [trace]="trace()"/> } @else { <p class="muted">Choose a request to see where its time went.</p> }</div>
          </div>
        }
        @case ('Logs') {
          <div class="table scroll"><table class="grid logs"><tbody>
            @for (l of o.logs; track $index) { <tr [class]="l.level.toLowerCase()"><td class="num">{{ clock(l.at) }}</td><td>{{ l.level }}</td><td><code>{{ l.message }}</code>@if (l.exception) { <pre>{{ l.exception }}</pre> }</td></tr> }
            @empty { <tr><td class="muted">Your code has not logged anything yet. Inject an ILogger and tell operations something useful.</td></tr> }
          </tbody></table></div>
        }
        @case ('Deployments') {
          <div class="table scroll"><table class="grid"><thead><tr><th>Build</th><th>Ticket</th><th>When</th><th>Status</th><th class="r">Pipeline</th></tr></thead><tbody>
            @for (d of deployments(); track d.build) { <tr><td class="num">{{ d.build }}</td><td>@if (d.quest === 'lab') { {{ d.title }} } @else { <a [routerLink]="['/ticket', d.quest]">{{ d.title }}</a> }</td><td class="num">{{ day(d.at) }}, {{ clock(d.at) }}</td><td [class.bad]="d.status !== 'live' && d.status !== 'replaced'">{{ d.status }}@if (d.note) { <small class="muted">{{ d.note }}</small> }</td><td class="r">{{ d.seconds }} s</td></tr> }
            @empty { <tr><td colspan="5" class="muted">Nothing has been deployed yet.</td></tr> }
          </tbody></table></div>
        }
      }
    } @else { <p class="muted">{{ problem() || 'Walking to the operations room…' }}</p> }`,
  styles: `
    :host { display: block; padding: 1.3rem 1.4rem 2rem; }
    header { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: end; gap: 1rem 2rem; margin-bottom: 1rem; }
    dl { display: flex; flex-wrap: wrap; gap: .4rem 1.8rem; margin: 0; } dt { font-size: .8rem; color: var(--slate-3); } dd { margin: 0; font-size: 1.1rem; font-weight: 680; } .bad { color: var(--bad); }
    .canary { padding: .55rem .9rem; margin-bottom: .7rem; background: var(--rufous-deep); border-radius: var(--r); font-size: .92rem; }
    .map { position: relative; height: 470px; background: var(--slate-8); border-radius: 12px 12px 0 0; overflow: hidden; }
    svg, .dots { position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none; }
    line { stroke: var(--slate-5); stroke-width: 1; vector-effect: non-scaling-stroke; } line.off { stroke-dasharray: 3 5; opacity: .5; } line.used { opacity: .55; }
    .dots ::ng-deep i { position: absolute; width: 9px; height: 9px; margin: -4.5px; border-radius: 50%; background: var(--yellow); box-shadow: 0 0 0 2px var(--slate-8); } .dots ::ng-deep i.bad { background: var(--bad); width: 12px; height: 12px; margin: -6px; }
    .node { position: absolute; translate: -50% -50%; display: flex; justify-content: space-between; align-items: baseline; gap: .7rem; width: 21%; min-width: 128px; padding: .35rem .7rem; border: 0; border-radius: 6px; background: var(--slate-6); font-size: .83rem; font-weight: 600; white-space: nowrap; }
    .node small { font-weight: 450; color: var(--slate-3); } .node.app { width: auto; min-width: 0; background: var(--rufous-deep); align-items: center; padding: .6rem .8rem; }
    .node.off { background: var(--slate-7); color: var(--slate-3); } .node.db { background: #37536a; } .node.hurt { background: #7c2d1c; } .node.hurt small { color: #ffd2c6; } .node.slow { background: #6a5410; } .node.slow small { color: #fbe49b; }
    .system:hover { background: var(--slate-5); } .system.on { outline: 2px solid var(--yellow); }
    .chaos { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; min-height: 54px; padding: .6rem 1rem; background: var(--slate-7); border-radius: 0 0 12px 12px; font-size: .9rem; }
    .charts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 1.2rem; margin: 1.1rem 0; padding: 1rem 1.1rem; background: var(--slate-8); border-radius: 12px; }
    .tabs { display: flex; gap: .2rem; } .tabs button { min-height: 40px; padding: 0 1.1rem; border: 0; border-radius: 9px 9px 0 0; background: none; color: var(--slate-3); font-weight: 600; } .tabs button[aria-selected='true'] { background: var(--slate-8); color: var(--mist); }
    .table, .detail { background: var(--slate-8); } .table { max-height: 400px; } .split { display: grid; grid-template-columns: minmax(0, 1.55fr) minmax(0, 1fr); gap: 2px; } .detail { padding: 1rem; max-height: 400px; overflow: auto; }
    .pick { cursor: pointer; } .pick:hover, .pick.on { background: var(--slate-7); } .pick td { white-space: nowrap; } .pick button { display: block; max-width: 215px; overflow: hidden; text-overflow: ellipsis; padding: 0; border: 0; background: none; text-align: left; }
    .logs pre { max-height: 120px; overflow: auto; } .logs .warning td:nth-child(2) { color: var(--yellow); } .logs .error td:nth-child(2) { color: var(--bad); } td small { display: block; }
    @media (max-width: 1000px) { .charts, .split { grid-template-columns: minmax(0, 1fr); } .map { height: 560px; } .node { min-width: 0; width: 34%; flex-direction: column; gap: 0; } }
  `,
})
export class OperationsPage {
  protected readonly live = inject(Live);
  private readonly api = inject(Api);
  private readonly dots = viewChild<ElementRef<HTMLElement>>('dots');
  protected readonly clock = clock; protected readonly count = count; protected readonly day = day; protected readonly ms = ms; protected readonly name = serviceName;

  protected readonly ops = signal<Ops | null>(null);
  protected readonly problem = signal('');
  protected readonly traces = signal<TraceRow[]>([]);
  protected readonly trace = signal<Trace | null>(null);
  protected readonly target = signal('');
  protected readonly tabs = ['Traces', 'Logs', 'Deployments'];
  protected readonly tab = signal('Traces');
  protected readonly faults: { mode: Fault; what: string }[] = [
    { mode: 'Healthy', what: 'Works as it should' }, { mode: 'Slow', what: 'Answers, but takes its time' }, { mode: 'Flaky', what: 'Fails now and then' }, { mode: 'Down', what: 'Answers nothing but 503' },
  ];

  protected readonly beat = this.live.heartbeat;
  protected readonly failed = computed(() => this.beat()?.failures ?? this.ops()?.failures ?? 0);
  protected readonly own = computed(() => this.ops()?.services.filter(s => s.kind === 'service') ?? []);
  protected readonly systems = computed(() => this.ops()?.services.filter(s => s.kind === 'system') ?? []);
  protected readonly deployments = computed(() => [...(this.ops()?.deployments ?? [])].sort((a, b) => b.build - a.build));
  protected readonly podNames = computed(() => this.ops()?.pods.map(p => p.name).join('\n'));
  protected readonly appSpot: Spot = { x: 62, y: 240 };
  private readonly spots = computed(() => {
    const map = new Map<string, Spot>();
    this.own().forEach((s, i, all) => map.set(s.id, { x: 400, y: 30 + (i * 420) / Math.max(1, all.length - 1) }));
    const right = ['bank-db', ...this.systems().map(s => s.id)];
    right.forEach((id, i) => map.set(id, { x: 850, y: 30 + (i * 420) / (right.length - 1) }));
    return map;
  });
  /** Which service was seen talking to which system. */
  private readonly seen = signal<ReadonlySet<string>>(new Set());
  protected readonly links = computed(() => [...this.seen()].map(key => { const [from, to] = key.split('>'); return { key, from: this.spot(from), to: this.spot(to) }; }));
  private readonly series = signal<MetricPoint[]>([]);
  /** The list stands still while the pointer is over it, so that a click hits what it aimed at. */
  protected reading = false;

  constructor() {
    void this.refresh(true);
    const timer = setInterval(() => void this.refresh(), 3000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
    effect(() => { this.live.chaos(); this.live.game(); untracked(() => void this.refresh()); });
    effect(() => { const beat = this.beat(); if (beat) untracked(() => { this.record(beat.metric); beat.pulses.slice(-12).forEach((p, i) => this.fly(p.service, p.targets, p.status >= 500, i * 40)); }); });
  }

  protected spot(id: string): Spot { return this.spots().get(id) ?? this.appSpot; }
  protected faultOf(id: string) { return this.systems().find(s => s.id === id)?.fault as ServiceHealth['fault']; }
  protected points(key: 'requests' | 'failures' | 'p95') { return this.series().map(p => ({ label: clock(p.at), value: p[key] })); }

  protected async refresh(first = false) {
    try {
      const [ops, traces] = await Promise.all([this.api.get<Ops>('ops'), this.tab() === 'Traces' && !this.reading ? this.api.get<TraceRow[]>('ops/traces') : Promise.resolve(this.traces())]);
      this.ops.set(ops);
      this.traces.set(traces);
      if (first) this.series.set(ops.series);
    } catch (e) { this.problem.set(explain(e)); }
  }

  protected async openTrace(id: string) {
    try { this.trace.set((await this.api.get<{ trace: Trace }>(`ops/traces/${id}`)).trace); } catch { this.live.toast('That trace is gone', 'The studio only keeps the latest few hundred.', 'problem'); }
  }

  protected async breakIt(mode: Fault) {
    const reply = await this.api.post<{ badge: Badge | null }>('ops/chaos', { system: this.target(), mode });
    this.live.badge(reply.badge);
    await this.refresh();
  }

  private record(point: MetricPoint) { this.series.update(list => (list.at(-1)?.at === point.at ? [...list.slice(0, -1), point] : [...list, point].slice(-60))); }

  /** Sends a dot along the map: from the app to the service, and on to whatever that service called. */
  private fly(service: string, targets: string[], bad: boolean, delay: number) {
    const holder = this.dots()?.nativeElement;
    if (!holder || document.hidden || !this.spots().has(service)) return;
    const known = targets.filter(t => this.spots().has(t));
    const fresh = known.map(t => `${service}>${t}`).filter(key => !this.seen().has(key));
    if (fresh.length) this.seen.update(set => new Set([...set, ...fresh]));
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const at = (s: Spot) => ({ left: `${s.x / 10}%`, top: `${s.y / 4.8}%` });
    const dot = document.createElement('i');
    if (bad) dot.className = 'bad';
    holder.append(dot);
    const end = known.at(-1);
    dot.animate([at(this.appSpot), at(this.spot(service)), ...(end ? [at(this.spot(end))] : [])], { duration: end ? 1100 : 600, delay, easing: 'ease-in-out', fill: 'backwards' }).finished.finally(() => dot.remove());
  }
}
