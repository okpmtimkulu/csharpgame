import { Component, ElementRef, computed, effect, inject, viewChild } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { count } from './core/format';
import { Live } from './core/live';
import { Phone } from './phone/phone';
import { PhoneState, features, keyOf } from './phone/state';
import { Icon, Stars } from './ui/icon';

/** What the player gets for a release: the feature first, then the points. */
@Component({
  selector: 'gl-award',
  imports: [Icon, Stars],
  template: `
    <dialog #box (close)="live.award.set(null)" aria-labelledby="award-title">
      @if (live.award(); as a) {
        <gl-stars [value]="a.award.stars"/>
        <h1 id="award-title">{{ a.award.first ? 'It is live' : a.award.stars > a.award.previousStars ? 'Better than before' : 'Live again' }}</h1>
        <p class="lead">{{ a.title }}</p>
        @if (a.award.first) { <p class="unlock"><gl-icon name="bolt" [solid]="true"/>{{ a.award.unlockText }}</p> }
        <p class="xp">{{ a.award.xp > 0 ? '+' + a.award.xp + ' XP' : 'No extra XP this time' }}</p>
        @if (a.award.stars < 3) { <p class="muted">{{ missing(a.award.stars) }}</p> }
        @if (a.award.promotion) { <p class="extra">You are promoted to <b>{{ a.award.promotion }}</b></p> }
        @for (b of a.award.badges; track b.id) { <p class="extra">Badge: <b>{{ b.title }}</b>. {{ b.how }}</p> }
        @if (a.award.nextSprint) { <p class="extra">The next sprint is open: <b>{{ a.award.nextSprint }}</b></p> }
        <footer>
          @if (screen(a.award.unlocks); as s) { <button class="btn" type="button" (click)="show(s)">Try it on the phone</button> }
          @else if (place(a.award.unlocks); as p) { <button class="btn" type="button" (click)="visit(p.path)">{{ p.text }}</button> }
          @if (live.nextTicket(); as next) { <button class="btn go" type="button" autofocus (click)="visit('/ticket/' + next.id)">Next: {{ next.title }}</button> }
          @else { <button class="btn go" type="button" (click)="visit('/career')">See your career</button> }
        </footer>
        <button class="btn quiet small stay" type="button" (click)="close()">Stay here</button>
      }
    </dialog>`,
  styles: `
    dialog { width: min(480px, calc(100vw - 2rem)); padding: 2rem 2.2rem 1.4rem; border: 0; border-radius: 16px; background: var(--slate-7); color: var(--mist); box-shadow: 0 30px 80px #000a; }
    dialog::backdrop { background: rgb(12 18 23 / .7); }
    dialog[open] { animation: rise .35s cubic-bezier(.2, .9, .3, 1.2); }
    @keyframes rise { from { opacity: 0; transform: translateY(24px) scale(.97); } }
    gl-stars { font-size: 2.1rem; }
    h1 { font-size: 2.3rem; margin-top: .7rem; }
    .lead { color: var(--slate-3); font-size: 1.05rem; margin-bottom: 1.2rem; }
    .unlock { display: flex; align-items: center; gap: .6rem; padding: .8rem 1rem; border-radius: var(--r); background: var(--rufous-deep); color: #fff; font-weight: 650; }
    .xp { margin: 1rem 0 .2rem; font-size: 1.35rem; font-weight: 720; font-stretch: 112%; }
    .extra { margin-top: .6rem; padding-top: .6rem; border-top: 1px solid var(--slate-6); }
    .extra b { color: var(--yellow); }
    footer { display: flex; flex-wrap: wrap; gap: .6rem; margin-top: 1.5rem; }
    footer .btn { flex: 1 1 auto; white-space: normal; }
    .stay { display: block; margin: .6rem auto 0; }
  `,
})
export class AwardDialog {
  protected readonly live = inject(Live);
  private readonly phone = inject(PhoneState);
  private readonly router = inject(Router);
  private readonly box = viewChild.required<ElementRef<HTMLDialogElement>>('box');

  constructor() {
    effect(() => { const box = this.box().nativeElement; if (this.live.award() && !box.open) box.showModal(); });
  }

  protected missing(stars: number) { return stars === 1 ? 'You can still earn two more stars by improving it.' : 'One more star for a version with every extra check passed, no warnings and no hints.'; }
  protected screen(unlocks: string) {
    const key = unlocks.startsWith('phone:') ? unlocks.slice(6) : '';
    return key ? (features.find(f => keyOf(f.id) === key)?.id ?? 'home') : '';
  }
  protected place(unlocks: string) {
    if (unlocks === 'web:site') return { path: '/site', text: 'Open the website' };
    if (unlocks.startsWith('backoffice:')) return { path: `/office/${unlocks.slice(11)}`, text: 'See it in the back office' };
    return { path: '/operations', text: 'See it in operations' };
  }
  protected close() { this.box().nativeElement.close(); }
  protected show(screen: string) { this.close(); this.phone.open.set(true); this.phone.go(screen); }
  protected visit(path: string) { this.close(); if (path === '/site') window.open('/site', '_blank'); else void this.router.navigateByUrl(path); }
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Phone, Icon, AwardDialog],
  template: `
    <a class="visually-hidden" href="#main">Skip to the page</a>
    <header>
      <a class="brand" routerLink="/"><img src="mark.svg" alt="" width="34" height="34">Go Live</a>
      <nav aria-label="Studio">
        <a routerLink="/" routerLinkActive="on" [routerLinkActiveOptions]="{ exact: true }">Board</a>
        <a routerLink="/office" routerLinkActive="on">Back office</a>
        <a routerLink="/operations" routerLinkActive="on">Operations</a>
        <a routerLink="/console" routerLinkActive="on">API console</a>
        <a routerLink="/lab" routerLinkActive="on">Lab</a>
      </nav>
      @if (live.game(); as g) {
        <a class="rank" routerLink="/career" routerLinkActive="on" [title]="g.nextRank ? g.nextRankXp! - g.xp + ' XP to ' + g.nextRank : 'The top'">
          <span>{{ g.rank }}<small class="num">{{ count(g.xp) }} XP</small></span>
          <i role="progressbar" [attr.aria-valuenow]="toNext()" aria-valuemin="0" aria-valuemax="100" aria-label="Progress to the next rank"><b [style.width.%]="toNext()"></b></i>
        </a>
      }
      <button class="btn small toggle" type="button" [attr.aria-pressed]="phone.open()" (click)="phone.open.set(!phone.open())"><gl-icon name="phone"/>The app</button>
    </header>
    @if (live.offline()) { <p class="offline" role="alert">No connection to the studio. Trying again…</p> }
    <main id="main"><router-outlet/></main>
    <aside [class.open]="phone.open()"><gl-phone/></aside>
    <gl-award/>
    <div class="toasts" aria-live="polite">
      @for (t of live.toasts(); track t.id) {
        <button type="button" [class]="t.kind" (click)="live.dismiss(t.id)"><b>{{ t.title }}</b><span>{{ t.text }}</span></button>
      }
    </div>`,
  styles: `
    :host { display: grid; grid: auto 1fr / minmax(0, 1fr) 372px; height: 100dvh; }
    header { grid-column: 1 / -1; display: flex; align-items: center; gap: 1.4rem; padding: 0 1.2rem; min-height: 56px; background: var(--slate-8); border-bottom: 1px solid var(--slate-6); }
    .brand { display: flex; align-items: center; gap: .6rem; color: inherit; text-decoration: none; font-weight: 760; font-stretch: 122%; font-size: 1.1rem; }
    nav { display: flex; align-self: stretch; overflow-x: auto; scrollbar-width: none; }
    nav a { display: flex; align-items: center; padding: 0 .85rem; color: var(--slate-3); text-decoration: none; font-weight: 550; white-space: nowrap; box-shadow: inset 0 -3px 0 transparent; }
    nav a:hover { color: var(--mist); }
    nav a.on { color: var(--mist); box-shadow: inset 0 -3px 0 var(--rufous); }
    .rank { margin-left: auto; display: grid; gap: .3rem; min-width: 215px; color: inherit; text-decoration: none; font-size: .84rem; font-weight: 600; }
    .rank span { display: flex; justify-content: space-between; gap: 1rem; white-space: nowrap; }
    .rank small { color: var(--slate-3); font-size: inherit; font-weight: 450; }
    .rank i { height: 5px; border-radius: 3px; background: var(--slate-6); overflow: hidden; }
    .rank b { display: block; height: 100%; background: var(--yellow); transition: width .8s; }
    .toggle { display: none; }
    .offline { grid-column: 1; position: fixed; inset: 56px 0 auto; z-index: 5; padding: .5rem; background: var(--yellow); color: #221a00; text-align: center; font-weight: 600; }
    main { grid-row: 2; min-width: 0; min-height: 0; overflow: auto; }
    aside { grid-row: 2; min-height: 0; padding: 1rem 1rem 1rem .5rem; }
    .toasts { position: fixed; z-index: 20; left: 1.2rem; bottom: 1.2rem; display: grid; gap: .5rem; width: min(340px, calc(100vw - 2rem)); }
    .toasts button { display: grid; gap: .15rem; padding: .75rem 1rem; border: 0; border-left: 4px solid var(--blue); border-radius: var(--r); background: var(--slate-6); text-align: left; box-shadow: 0 12px 30px #0007; animation: slide .3s; }
    .toasts .badge { border-color: var(--yellow); }
    .toasts .problem { border-color: var(--bad); }
    .toasts span { color: #c8d5de; font-size: .86rem; }
    @keyframes slide { from { opacity: 0; transform: translateX(-20px); } }
    @media (max-width: 1240px) {
      :host { grid-template-columns: minmax(0, 1fr); }
      .toggle { display: inline-flex; }
      aside { position: fixed; z-index: 10; right: 0; top: 56px; bottom: 0; width: 384px; max-width: 100vw; padding: 1rem; background: rgb(20 28 35 / .85); translate: 100% 0; visibility: hidden; transition: translate .25s, visibility .25s; }
      aside.open { translate: 0 0; visibility: visible; }
    }
    @media (max-width: 860px) {
      header { flex-wrap: wrap; gap: .3rem .9rem; padding: .5rem .8rem; }
      nav { order: 3; width: 100%; height: 42px; }
      .rank { min-width: 0; } .rank small, .rank i { display: none; }
      aside { top: 104px; }
    }
  `,
})
export class App {
  protected readonly live = inject(Live);
  protected readonly phone = inject(PhoneState);
  protected readonly count = count;
  protected readonly toNext = computed(() => { const g = this.live.game(); return !g ? 0 : g.nextRankXp ? Math.round(((g.xp - g.rankXp) / (g.nextRankXp - g.rankXp)) * 100) : 100; });
}
