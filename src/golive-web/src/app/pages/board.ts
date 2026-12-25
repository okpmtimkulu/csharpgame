import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { count } from '../core/format';
import { Live } from '../core/live';
import { QuestSummary } from '../core/models';
import { Icon, Stars } from '../ui/icon';

const kinds: Record<string, string> = { csharp: 'C#', sql: 'T-SQL', infra: 'Infrastructure', angular: 'Angular', web: 'HTML and CSS', review: 'Code review', loadtest: 'Load test' };

/** The sprint board. */
@Component({
  selector: 'gl-board',
  imports: [RouterLink, FormsModule, Icon, Stars],
  template: `
    @if (live.game(); as g) {
      @if (!g.player) {
        <section class="hello">
          <div>
            <h1>Kestrel Private Bank opens soon. You are its engineer.</h1>
            <p>The app on the right is empty, because nobody has written the bank yet. Pick up tickets, write real C#, SQL, Angular and infrastructure code, and watch the app fill up with everything a private bank does.</p>
            <form (ngSubmit)="join()"><label class="field">What do we call you? <input name="name" maxlength="40" autocomplete="given-name" [(ngModel)]="name"></label><button class="btn go" [disabled]="!name.trim()">Start my first day</button></form>
          </div>
          <img src="kestrel.svg" alt="A kestrel hovering over a field">
        </section>
      }
      <ol class="sprints" aria-label="Sprints">
        @for (s of g.sprints; track s.id) {
          <li><button type="button" [class.on]="s.id === chosen()" [attr.aria-current]="s.id === chosen() ? 'step' : null" (click)="chosen.set(s.id)">
            <small>Sprint {{ s.number }}@if (!s.unlocked) { <gl-icon name="lock"/> }</small><b>{{ s.title }}</b>
            <span class="ticks" [attr.aria-label]="done(s.quests) + ' of ' + s.quests.length + ' shipped'" role="img">@for (q of s.quests; track q.id) { <i [class.full]="q.shipped"></i> }</span>
          </button></li>
        }
      </ol>

      @if (sprint(); as s) {
        <header>
          <div><h1>{{ s.title }}</h1><p class="muted">{{ s.goal }}</p></div>
          @if (s.unlocked) {
            <a class="btn" [routerLink]="['/architecture', s.id]"><gl-icon name="people"/>Architecture board{{ s.board.answered ? ', ' + s.board.right + ' of ' + s.board.questions + ' right' : '' }}</a>
          }
        </header>
        @if (!s.unlocked) {
          <section class="closed"><gl-icon name="lock"/><p>Ship two tickets from the sprint before this one to open it.<br><button type="button" class="link" (click)="unlockAll()">Or open every sprint, if you would rather look around freely.</button></p></section>
        }
        <div class="columns" [class.dim]="!s.unlocked">
          @for (column of columns(); track column.title) {
            <section>
              <h2>{{ column.title }}<span class="num">{{ column.quests.length }}</span></h2>
              @for (q of column.quests; track q.id) {
                <a class="card" [class.incident]="q.type === 'incident'" [routerLink]="s.unlocked ? ['/ticket', q.id] : null" [attr.aria-disabled]="!s.unlocked">
                  <span class="meta"><span class="num">{{ q.number }}</span>{{ kindOf(q) }}<span class="xp num">{{ q.shipped ? '' : q.xp + ' XP' }}</span></span>
                  <b>{{ q.title }}</b>
                  <span class="unlock">{{ q.unlockText }}</span>
                  @if (q.shipped) { <gl-stars [value]="q.stars"/> }
                </a>
              } @empty { <p class="none">{{ column.empty }}</p> }
            </section>
          }
        </div>
      }
      <footer class="num">{{ g.shipped }} of {{ g.total }} tickets shipped{{ g.clients ? ', ' + count(g.clients) + ' clients served' : '' }}</footer>
    } @else { <p class="loading">Opening the studio…</p> }`,
  styles: `
    :host { display: block; padding: 1.2rem 1.4rem 2rem; }
    .loading { padding: 3rem; color: var(--slate-3); }
    .hello { display: grid; grid-template-columns: 1fr minmax(220px, 40%); margin-bottom: 1.4rem; border-radius: 14px; overflow: hidden; background: var(--slate-7); }
    .hello > div { padding: 1.9rem 2rem; display: grid; gap: 1rem; align-content: center; }
    .hello h1 { font-size: clamp(1.5rem, 2.3vw, 2.2rem); font-stretch: 122%; }
    .hello p { max-width: 56ch; color: #c8d5de; }
    .hello img { width: 100%; height: 100%; min-height: 230px; object-fit: cover; }
    .hello form { display: flex; align-items: end; gap: .7rem; flex-wrap: wrap; }
    .hello .field { width: 230px; }
    .hello .btn { min-height: 42px; }
    .sprints { display: grid; grid-template-columns: repeat(8, minmax(104px, 1fr)); gap: 3px; overflow-x: auto; scrollbar-width: none; }
    .sprints button { display: grid; gap: .25rem; grid-template-rows: auto auto 1fr; width: 100%; height: 100%; min-height: 84px; padding: .6rem .75rem .7rem; border: 0; background: var(--slate-8); text-align: left; line-height: 1.2; }
    .sprints li:first-child button { border-radius: 10px 0 0 10px; } .sprints li:last-child button { border-radius: 0 10px 10px 0; }
    .sprints button:hover { background: var(--slate-7); }
    .sprints button.on { background: var(--slate-6); }
    .sprints small { display: flex; align-items: center; gap: .3rem; color: var(--slate-3); }
    .sprints b { font-weight: 620; font-size: .9rem; }
    .ticks { display: flex; gap: 3px; align-self: end; }
    .ticks i { flex: 1; max-width: 22px; height: 5px; border-radius: 2px; background: var(--slate-5); }
    .ticks .full { background: var(--yellow); }
    header { display: flex; justify-content: space-between; align-items: end; gap: 1rem; flex-wrap: wrap; margin: 1.6rem 0 1.1rem; }
    header p { margin-top: .3rem; }
    .closed { display: flex; gap: 1rem; padding: 1rem 1.2rem; margin-bottom: 1rem; border-radius: 10px; background: var(--slate-7); font-size: 1rem; }
    .closed gl-icon { font-size: 1.3rem; color: var(--yellow); }
    .link { padding: 0; border: 0; background: none; color: var(--blue); text-decoration: underline; text-align: left; }
    .columns { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 1.1rem; align-items: start; }
    .columns.dim { opacity: .55; }
    h2 { display: flex; gap: .5rem; font-size: .95rem; margin-bottom: .7rem; }
    h2 span { color: var(--slate-3); font-weight: 450; }
    .card { display: grid; gap: .35rem; margin-bottom: .6rem; padding: .85rem 1rem .9rem; border-radius: 9px; background: var(--slate-7); color: inherit; text-decoration: none; transition: background .15s, transform .15s; }
    a.card[href]:hover { background: var(--slate-6); transform: translateY(-2px); }
    .card b { font-size: 1.04rem; font-weight: 660; line-height: 1.25; }
    .meta { display: flex; gap: .55rem; font-size: .8rem; color: var(--slate-3); }
    .xp { margin-left: auto; }
    .unlock { font-size: .87rem; color: #c8d5de; }
    .incident { background: #4a2a25; } a.incident[href]:hover { background: #5b332c; }
    .incident .meta, .incident .unlock { color: #f3c4b7; }
    .none { padding: 1.2rem 1rem; border-radius: 9px; background: var(--slate-8); color: var(--slate-3); font-size: .9rem; }
    footer { margin-top: 1.4rem; color: var(--slate-3); font-size: .88rem; }
    @media (max-width: 760px) { .columns, .hello { grid-template-columns: 1fr; } .hello img { order: -1; min-height: 150px; max-height: 200px; } }
  `,
})
export class BoardPage {
  protected readonly live = inject(Live);
  private readonly api = inject(Api);
  protected readonly count = count;
  protected readonly chosen = signal('');
  protected name = '';

  protected readonly sprint = computed(() => this.live.game()?.sprints.find(s => s.id === this.chosen()));
  protected readonly columns = computed(() => {
    const quests = this.sprint()?.quests ?? [];
    return [
      { title: 'To do', empty: 'Everything is picked up.', quests: quests.filter(q => !q.shipped && !q.started) },
      { title: 'In progress', empty: 'Open a ticket to start on it.', quests: quests.filter(q => !q.shipped && q.started) },
      { title: 'Live', empty: 'Nothing is live yet.', quests: quests.filter(q => q.shipped) },
    ];
  });

  constructor() {
    // Start at the sprint that needs work.
    effect(() => {
      const game = this.live.game();
      if (!game || untracked(this.chosen)) return;
      const next = this.live.nextTicket();
      this.chosen.set((next && this.live.sprintOf(next.id)?.id) ?? game.sprints[game.sprints.length - 1].id);
    });
  }

  protected done(quests: QuestSummary[]) { return quests.filter(q => q.shipped).length; }
  protected kindOf(quest: QuestSummary) { return quest.type === 'incident' ? `Incident, ${kinds[quest.kind]}` : kinds[quest.kind]; }
  protected async join() { this.live.game.set(await this.api.put('game', { name: this.name })); }
  protected async unlockAll() { this.live.game.set(await this.api.put('game', { unlockAll: true })); }
}
