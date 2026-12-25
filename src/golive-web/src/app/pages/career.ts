import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, explain } from '../core/api';
import { count } from '../core/format';
import { Live } from '../core/live';
import { Game } from '../core/models';
import { Icon } from '../ui/icon';

/** What the player has shown to be able to do, next to what the job asks for. */
@Component({
  selector: 'gl-career',
  imports: [Icon, RouterLink],
  template: `
    @if (live.game(); as g) {
      <header>
        <h1>{{ g.player || 'You' }}, {{ g.rank }}</h1>
        <p class="muted num">{{ count(g.xp) }} XP, {{ g.shipped }} of {{ g.total }} tickets, {{ stars() }} of {{ g.total * 3 }} stars</p>
        <ol class="ranks">@for (r of g.ranks; track r.title) { <li [class.reached]="g.xp >= r.xp" [class.now]="g.rank === r.title"><b>{{ r.title }}</b><small class="num">{{ count(r.xp) }} XP</small></li> }</ol>
      </header>

      <h2>What the job asks for, and what you have shown</h2>
      <ul class="skills">
        @for (s of g.skills; track s.id) {
          <li>
            <div><b>{{ s.title }}</b><small>{{ s.from }}</small></div>
            <span class="meter" role="meter" [attr.aria-valuenow]="s.stars" aria-valuemin="0" [attr.aria-valuemax]="s.maxStars" [attr.aria-label]="s.title"><i [style.width.%]="s.maxStars ? s.stars / s.maxStars * 100 : 0"></i></span>
            <span class="num of">{{ s.stars }} of {{ s.maxStars }} stars</span>
            @if (nextFor(g, s.tickets); as t) { <a [routerLink]="['/ticket', t.id]">{{ t.title }}</a> } @else { <span class="muted">All shipped</span> }
          </li>
        }
      </ul>

      <h2>Badges</h2>
      <ul class="badges">@for (b of g.badges; track b.id) { <li [class.earned]="b.earnedAt"><gl-icon [name]="b.earnedAt ? 'star' : 'lock'" [solid]="!!b.earnedAt"/><div><b>{{ b.title }}</b><small>{{ b.how }}</small></div></li> }</ul>

      <h2>Start again</h2>
      <p class="muted">This clears your progress, your code and the bank's data.</p>
      <button class="btn" type="button" (click)="reset()">{{ sure() ? 'Yes, clear everything' : 'Reset the game' }}</button>
      @if (sure()) { <button class="btn quiet" type="button" (click)="sure.set(false)">Keep it</button> }
    }`,
  styles: `
    :host { display: block; padding: 1.4rem 1.6rem 3rem; max-width: 1060px; } h1 { font-size: 2rem; } h2 { margin: 2.2rem 0 .8rem; } header p { margin-top: .3rem; }
    .ranks { display: grid; grid-auto-flow: column; grid-auto-columns: minmax(110px, 1fr); gap: 3px; margin-top: 1.2rem; overflow-x: auto; } .ranks li { padding: .7rem .8rem; background: var(--slate-8); border-top: 4px solid var(--slate-6); color: var(--slate-3); line-height: 1.25; } .ranks b { display: block; font-size: .87rem; font-weight: 600; } .ranks .reached { border-color: var(--yellow); color: var(--mist); } .ranks .now { background: var(--slate-6); }
    small { color: var(--slate-3); }
    .skills li { display: grid; grid-template-columns: minmax(200px, 1.5fr) minmax(110px, 1fr) 110px minmax(140px, 1fr); gap: .3rem 1.2rem; align-items: center; padding: .6rem 0; border-top: 1px solid var(--slate-7); font-size: .9rem; } .skills b { font-weight: 620; font-size: .97rem; } .skills small { display: block; }
    .meter { height: 10px; border-radius: 3px; background: #4d4425; overflow: hidden; } .meter i { display: block; height: 100%; background: var(--yellow); } .of { color: var(--slate-3); }
    .badges { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: .5rem; } .badges li { display: flex; gap: .8rem; padding: .75rem .9rem; border-radius: 9px; background: var(--slate-8); color: var(--slate-3); } .badges small { display: block; line-height: 1.35; } .badges .earned { background: var(--slate-6); color: var(--mist); } .badges gl-icon { font-size: 1.3rem; margin-top: .1rem; } .badges .earned gl-icon { color: var(--yellow); } .badges .earned small { color: #c8d5de; }
    .btn { margin-top: .7rem; }
    @media (max-width: 760px) { .skills li { grid-template-columns: 1fr 1fr; } }
  `,
})
export class CareerPage {
  protected readonly live = inject(Live);
  private readonly api = inject(Api);
  protected readonly count = count;
  protected readonly sure = signal(false);
  protected readonly stars = computed(() => this.live.game()?.sprints.flatMap(s => s.quests).reduce((n, q) => n + q.stars, 0) ?? 0);

  protected nextFor(game: Game, tickets: string[]) { return game.sprints.flatMap(s => s.quests).find(q => tickets.includes(q.id) && !q.shipped); }

  protected async reset() {
    if (!this.sure()) { this.sure.set(true); return; }
    try { await this.api.post('game/reset'); location.assign('/'); } catch (e) { this.live.toast('Nothing was cleared', explain(e), 'problem'); }
  }
}
