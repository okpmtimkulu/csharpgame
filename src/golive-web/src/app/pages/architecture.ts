import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, explain } from '../core/api';
import { Live } from '../core/live';
import { ArchitectureBoard, Badge } from '../core/models';

/** Three questions per sprint, of the kind a design review asks. The first answer counts. */
@Component({
  selector: 'gl-architecture',
  imports: [RouterLink],
  template: `
    <p class="crumb"><a routerLink="/">Board</a></p>
    @if (board(); as b) {
      <h1>Architecture board: {{ b.title }}</h1>
      <p class="muted">Three questions, 40 XP each. Your first answer counts, as it does in a real meeting.</p>
      @for (q of b.questions; track q.ask; let n = $index) {
        <section>
          <h2>{{ q.ask }}</h2>
          @for (o of q.options; track o; let i = $index) {
            <button type="button" [disabled]="q.chosen !== null" [class.right]="q.answer === i" [class.wrong]="q.chosen === i && q.answer !== i" (click)="choose(n, i)">{{ o }}@if (q.chosen === i) { <small>Your answer</small> }</button>
          }
          @if (q.explain) { <p class="why" role="status"><b>{{ q.chosen === q.answer ? 'Right.' : 'Not quite.' }}</b> {{ q.explain }}</p> }
        </section>
      }
      @if (finished()) { <a class="btn go" routerLink="/">Back to the board</a> }
    } @else { <p class="muted">{{ problem() || 'Finding a meeting room…' }}</p> }`,
  styles: `
    :host { display: block; max-width: 780px; padding: 1.3rem 1.6rem 3rem; }
    h1 { margin: .6rem 0 .4rem; } section { margin: 1.8rem 0; } h2 { margin-bottom: .8rem; font-size: 1.1rem; font-stretch: 106%; line-height: 1.4; font-weight: 650; }
    section button { display: flex; justify-content: space-between; gap: 1rem; width: 100%; margin-bottom: .4rem; padding: .75rem 1rem; border: 1px solid var(--slate-5); border-radius: 9px; background: none; text-align: left; }
    section button:hover:not(:disabled) { background: var(--slate-7); } section button:disabled { cursor: default; border-color: var(--slate-6); } section button.right { border-color: var(--good); background: #1f4236; } section button.wrong { border-color: var(--bad); background: #4a2a25; }
    small { white-space: nowrap; color: var(--slate-3); } .why { margin-top: .7rem; color: #dbe5ec; }
  `,
})
export class ArchitecturePage {
  readonly sprint = input.required<string>();
  private readonly api = inject(Api);
  private readonly live = inject(Live);
  protected readonly board = signal<ArchitectureBoard | null>(null);
  protected readonly problem = signal('');
  protected readonly finished = computed(() => this.board()?.questions.every(q => q.chosen !== null));

  constructor() {
    effect(() => { const id = this.sprint(); untracked(() => void this.api.get<ArchitectureBoard>(`board/${id}`).then(b => this.board.set(b), e => this.problem.set(explain(e)))); });
  }

  protected async choose(question: number, answer: number) {
    try {
      const reply = await this.api.post<{ board: ArchitectureBoard; badges: Badge[] }>(`board/${this.sprint()}/${question}`, { answer });
      this.board.set(reply.board);
      reply.badges.forEach(b => this.live.badge(b));
    } catch (e) { this.live.toast('That did not work', explain(e), 'problem'); }
  }
}
