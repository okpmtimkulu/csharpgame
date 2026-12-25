import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** One small set of line icons, drawn on a 20 by 20 grid. */
const paths: Record<string, string> = {
  home: 'M3 9.5 10 3l7 6.500V17h-5v-5H8v5H3Z',
  swap: 'M4 7h11M12 4l3 3-3 3M16 13H5M8 10l-3 3 3 3',
  people: 'M7 9a2.500 2.500 0 1 0 0-5 2.500 2.500 0 0 0 0 5ZM2 16c0-3 2-4.500 5-4.500S12 13 12 16M13.500 9a2 2 0 1 0 0-4M14 11.500c2.500 0 4 1.500 4 4',
  send: 'M17 3 9 11M17 3l-5 14-3-6-6-3Z',
  check: 'M4 10.500 8 14.500 16 5.500',
  stamp: 'M4 17h12M5 14h10v-2.500H11.500L12.500 6a2.500 2.500 0 1 0-5 0l1 5.500H5Z',
  user: 'M10 9.500a3 3 0 1 0 0-6 3 3 0 0 0 0 6ZM4 17c0-3.500 2.500-5 6-5s6 1.500 6 5',
  chat: 'M3 4h14v9.500H9L5.500 17v-3.500H3Z',
  card: 'M2.500 5h15v10.500h-15ZM2.500 8.500h15M5.500 12.500h3',
  tap: 'M6 7.500a4 4 0 0 1 0 5M9 5a8 8 0 0 1 0 10M12 3a12 12 0 0 1 0 14',
  globe: 'M10 17a7 7 0 1 0 0-14 7 7 0 0 0 0 14ZM3 10h14M10 3c2.500 2 3 4.500 3 7s-.5 5-3 7c-2.500-2-3-4.500-3-7s.5-5 3-7Z',
  chart: 'M3 16.500h14M4 13l4-4.500 3 2.500 5-6.500',
  scale: 'M10 3v14M5 17h10M4 5.500h12M4 5.500 2 11h4ZM16 5.500 14 11h4Z',
  gift: 'M3 8h14v3H3ZM4.500 11v6h11v-6M10 8v9M10 8C7 8 6 6.500 6.500 5S10 4.500 10 8c0-3.500 3-4.500 3.500-3S13 8 10 8Z',
  pie: 'M10 3v7h7A7 7 0 1 1 10 3ZM13 3.500A7 7 0 0 1 16.500 7H13Z',
  ticket: 'M3 6h14v2.500a1.500 1.500 0 0 0 0 3V14H3v-2.500a1.500 1.500 0 0 0 0-3ZM12 6v8',
  phone: 'M4 3.500 7 3l1.500 4L6.500 8.500c1 2.500 2.500 4 5 5L13 11.500l4 1.500-.5 3C10 18 2 10 4 3.500Z',
  doc: 'M5 2.500h7L15.500 6v11.500H5ZM11.500 2.500V6.500h4M7.500 10h5M7.500 13h5',
  plus: 'M10 4v12M4 10h12',
  search: 'M8.500 14a5.500 5.500 0 1 0 0-11 5.500 5.500 0 0 0 0 11ZM12.500 12.500 17 17',
  back: 'M12.500 4 6.500 10l6 6',
  next: 'M7.500 4l6 6-6 6',
  lock: 'M5 9h10v8H5ZM7 9V6.500a3 3 0 0 1 6 0V9',
  cross: 'M5 5l10 10M15 5 5 15',
  play: 'M6 4v12l10-6Z',
  bolt: 'M11 2.500 4.500 11H9l-1 6.500L15 9h-4.500Z',
  eye: 'M2 10c2-3.500 5-5 8-5s6 1.500 8 5c-2 3.500-5 5-8 5s-6-1.500-8-5ZM10 12.500a2.500 2.500 0 1 0 0-5 2.500 2.500 0 0 0 0 5Z',
  bulb: 'M7.500 14.500h5M8 17h4M7.500 14.500c0-2-2.500-3-2.500-6a5 5 0 0 1 10 0c0 3-2.500 4-2.500 6',
  wing: 'M3 5c5 0 9 1 14 7-3 .5-5 0-7-.5.5 1.500 1 2.500 2 4C7 15 4 11 3 5Z',
  star: 'M10 2.800 12.200 7.500l5.100.6-3.800 3.500 1 5L10 14.100 5.500 16.600l1-5L2.700 8.100l5.100-.6Z',
  reset: 'M4 10a6 6 0 1 0 2-4.500M4 3v4h4',
  cloud: 'M6 15.500a3.500 3.500 0 0 1-.5-7A5 5 0 0 1 15 8a3.800 3.800 0 0 1-.5 7.500Z',
};

@Component({
  selector: 'gl-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<svg viewBox="0 0 20 20" aria-hidden="true" [class.solid]="solid()"><path [attr.d]="path()"/></svg>`,
  styles: `
    :host { display: inline-flex; width: 1.25em; height: 1.25em; flex: none; }
    svg { width: 100%; height: 100%; fill: none; stroke: currentColor; stroke-width: 1.6; stroke-linecap: round; stroke-linejoin: round; }
    svg.solid { fill: currentColor; stroke-width: 1; }
  `,
})
export class Icon {
  readonly name = input.required<string>();
  readonly solid = input(false);
  protected path() { return paths[this.name()] ?? ''; }
}

/** Three stars: shipped, on your own, and clean. */
@Component({
  selector: 'gl-stars',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span role="img" [attr.aria-label]="value() + ' of 3 stars'">@for (n of [1, 2, 3]; track n) { <gl-icon name="star" [solid]="n <= value()" [class.on]="n <= value()"/> }</span>`,
  styles: `
    span { display: inline-flex; gap: .1rem; color: var(--slate-5); }
    .on { color: var(--yellow); }
  `,
})
export class Stars { readonly value = input.required<number>(); }
