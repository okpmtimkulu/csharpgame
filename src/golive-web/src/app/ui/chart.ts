import { Component, ElementRef, computed, inject, input, signal } from '@angular/core';

export interface ChartPoint { label: string; value: number }

/** One measure over time: a thin line over a light wash, with the value under the pointer. */
@Component({
  selector: 'gl-chart',
  template: `
    <figure>
      <figcaption>{{ title() }}<b class="num">{{ shown() ? show(shown()!.value) : '' }}</b><small>{{ hover() === null ? '' : shown()?.label }}</small></figcaption>
      <svg [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="title() + ', now ' + (last() ? show(last()!.value) : 'no data')" (pointermove)="move($event)" (pointerleave)="hover.set(null)">
        @for (y of [0, 0.5, 1]; track y) { <line class="grid" [attr.x1]="0" [attr.x2]="width" [attr.y1]="top + y * plot" [attr.y2]="top + y * plot"/> }
        @if (limitY(); as y) { <line class="limit" [attr.x1]="0" [attr.x2]="width" [attr.y1]="y" [attr.y2]="y"/> }
        @if (points().length > 1) {
          <path class="wash" [style.fill]="color()" [attr.d]="path() + 'L' + width + ' ' + (top + plot) + 'L0 ' + (top + plot) + 'Z'"/>
          <path class="line" [style.stroke]="color()" [attr.d]="path()"/>
        }
        @if (hover() !== null) { <line class="cross" [attr.x1]="x(hover()!)" [attr.x2]="x(hover()!)" [attr.y1]="top" [attr.y2]="top + plot"/> }
      </svg>
      @if (shown(); as p) { <i class="mark" [style.background]="color()" [style.left.%]="x(hover() ?? points().length - 1) / width * 100" [style.top.px]="(y(p.value)) / height * 100 * rows / 100"></i> }
      <span class="tick num" [style.top.px]="top * rows / height">{{ show(max()) }}</span><span class="tick num" [style.top.px]="(top + plot) * rows / height">{{ show(0) }}</span>
      @if (limitY(); as y) { <span class="tick limit-name" [style.top.px]="y * rows / height">{{ limitName() }}, {{ show(limit()!) }}</span> }
    </figure>`,
  styles: `
    figure { position: relative; margin: 0; padding-top: 1.9rem; }
    figcaption { position: absolute; top: 0; left: 0; right: 0; display: flex; align-items: baseline; gap: .6rem; font-size: .85rem; color: var(--slate-3); }
    figcaption b { color: var(--mist); font-size: 1.15rem; font-weight: 700; }
    svg { display: block; width: 100%; height: 130px; touch-action: none; }
    .grid { stroke: var(--slate-6); stroke-width: 1; vector-effect: non-scaling-stroke; }
    .limit { stroke: var(--slate-3); stroke-width: 1.5; stroke-dasharray: 6 4; vector-effect: non-scaling-stroke; }
    .cross { stroke: var(--slate-3); stroke-width: 1; vector-effect: non-scaling-stroke; }
    .line { fill: none; stroke-width: 2; stroke-linejoin: round; stroke-linecap: round; vector-effect: non-scaling-stroke; }
    .wash { opacity: .12; }
    .mark { position: absolute; width: 10px; height: 10px; margin: calc(1.9rem - 5px) 0 0 -5px; border-radius: 50%; box-shadow: 0 0 0 2px var(--slate-8); pointer-events: none; }
    .tick { position: absolute; left: 0; margin-top: calc(1.9rem - 1.35em); font-size: .72rem; color: var(--slate-3); pointer-events: none; text-shadow: 0 0 4px var(--slate-8), 0 0 4px var(--slate-8); }
    .limit-name { left: auto; right: 0; }
  `,
})
export class Chart {
  readonly title = input.required<string>();
  readonly points = input.required<ChartPoint[]>();
  readonly color = input('var(--mark-1)');
  readonly unit = input('');
  readonly limit = input<number | null>(null);
  readonly limitName = input('Limit');

  protected readonly width = 600;
  protected readonly height = 130;
  protected readonly rows = 130;
  protected readonly top = 14;
  protected readonly plot = 112;
  protected readonly hover = signal<number | null>(null);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);

  /** The top of the scale: a round number just above the highest value. */
  protected readonly max = computed(() => {
    const high = Math.max(1, this.limit() ?? 0, ...this.points().map(p => p.value));
    const step = 10 ** Math.floor(Math.log10(high));
    return [1, 2, 2.5, 5, 10].map(n => n * step).find(n => n >= high)!;
  });
  protected readonly last = computed(() => this.points().at(-1));
  protected readonly shown = computed(() => { const h = this.hover(); return h === null ? this.last() : this.points()[h]; });
  protected readonly path = computed(() => this.points().map((p, i) => `${i ? 'L' : 'M'}${this.x(i).toFixed(1)} ${this.y(p.value).toFixed(1)}`).join(''));
  protected readonly limitY = computed(() => (this.limit() === null ? 0 : this.y(this.limit()!)));

  protected x(i: number) { return this.points().length < 2 ? this.width : (i / (this.points().length - 1)) * this.width; }
  protected y(value: number) { return this.top + (1 - Math.min(value, this.max()) / this.max()) * this.plot; }
  protected show(value: number) { return `${value >= 100 || Number.isInteger(value) ? Math.round(value).toLocaleString('en-ZA') : value.toFixed(1)}${this.unit()}`; }
  protected move(event: PointerEvent) {
    const box = this.element.nativeElement.querySelector('svg')!.getBoundingClientRect();
    const n = this.points().length;
    if (n > 1) this.hover.set(Math.max(0, Math.min(n - 1, Math.round(((event.clientX - box.left) / box.width) * (n - 1)))));
  }
}
