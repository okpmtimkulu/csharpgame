import type * as Monaco from 'monaco-editor';
import { Component, DestroyRef, ElementRef, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, explain } from '../core/api';
import { EditorService } from '../core/editor';
import { Live } from '../core/live';
import { CheckResult, CodeIssue, PipelineUpdate, ReleaseResult } from '../core/models';
import { Icon } from '../ui/icon';
import { Findings, Pipeline } from '../ui/results';

/** No ticket, no tests: the player's own endpoints, in the same bank. */
@Component({
  selector: 'gl-lab',
  imports: [Icon, Pipeline, Findings, RouterLink],
  template: `
    <header><div><h1>Lab</h1><p class="muted">Nobody asked for this, which is the point. Your endpoints go live under <code>/lab</code>, with the real database and every internal system.</p></div>
      <button class="btn go" type="button" [disabled]="busy()" (click)="deploy()"><gl-icon name="bolt" [solid]="true"/>{{ busy() ? 'Deploying…' : 'Deploy' }}</button></header>
    <div #editor class="editor" aria-label="Code editor"></div>
    <div class="output scroll">
      @if (pipeline(); as p) { <gl-pipeline [update]="p"/> }
      @if (message()) { <p class="headline" role="status">{{ message() }} @if (live_()) { <a routerLink="/console">Call it in the API console</a> }</p> }
      <gl-findings [result]="result()" (goto)="jump($event)"/>
      @if (!pipeline() && !message()) { <p class="muted">Available: BankDb, CurrentClient, IHttpClientFactory with the names crm, kyc, payments-hub, card-management, treasury, market-data, credit-bureau and aml, IMemoryCache, IEventPublisher, TimeProvider and ILogger.</p> }
    </div>`,
  styles: `
    :host { display: flex; flex-direction: column; height: 100%; } header { display: flex; align-items: center; justify-content: space-between; gap: 1.5rem; padding: 1.1rem 1.4rem; } header p { margin-top: .25rem; }
    .editor { flex: 1 1 0; min-height: 260px; background: #151d24; } .output { flex: 0 0 auto; max-height: 40%; padding: .9rem 1.4rem 1.2rem; background: var(--slate-8); border-top: 1px solid var(--slate-6); } .headline { margin: .8rem 0 .4rem; font-weight: 650; }
  `,
})
export class LabPage {
  private readonly api = inject(Api);
  private readonly editors = inject(EditorService);
  private readonly live = inject(Live);
  private readonly holder = viewChild.required<ElementRef<HTMLElement>>('editor');
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly live_ = signal(false);
  protected readonly pipeline = signal<PipelineUpdate | null>(null);
  protected readonly result = signal<CheckResult | null>(null);
  private monaco?: typeof Monaco;
  private editor?: Monaco.editor.IStandaloneCodeEditor;
  private gone = false;

  constructor() {
    afterNextRender(() => void this.start());
    inject(DestroyRef).onDestroy(() => { this.gone = true; this.editor?.getModel()?.dispose(); this.editor?.dispose(); });
  }

  private async start() {
    try {
      const [monaco, lab] = await Promise.all([this.editors.load(), this.api.get<{ code: string; deployed: boolean }>('lab')]);
      if (this.gone) return;
      this.monaco = monaco;
      const model = monaco.editor.createModel(lab.code, 'csharp');
      let timer: ReturnType<typeof setTimeout>;
      model.onDidChangeContent(() => { clearTimeout(timer); timer = setTimeout(() => void this.look(model), 650); });
      this.editor = monaco.editor.create(this.holder().nativeElement, { model, theme: 'kestrel', automaticLayout: true, fontFamily: '"JetBrains Mono Variable", monospace', fontSize: 13.5, lineHeight: 21, minimap: { enabled: false }, scrollBeyondLastLine: false, padding: { top: 12 }, fixedOverflowWidgets: true, ariaLabel: 'Your lab module' });
      if (lab.deployed) { this.message.set('Your lab is live.'); this.live_.set(true); }
    } catch (e) { this.message.set(explain(e)); }
  }

  private async look(model: Monaco.editor.ITextModel) {
    const version = model.getVersionId();
    const issues = await this.api.post<CodeIssue[]>('code/analyze', { code: model.getValue() }).catch(() => []);
    if (!model.isDisposed() && model.getVersionId() === version) this.editors.mark(this.monaco!, model, issues);
  }

  protected jump(issue: CodeIssue) { this.editor?.revealLineInCenter(issue.line); this.editor?.setPosition({ lineNumber: issue.line, column: issue.column }); this.editor?.focus(); }

  protected async deploy() {
    if (!this.editor) return;
    this.busy.set(true); this.message.set(''); this.live_.set(false);
    try {
      const release = await this.api.post<ReleaseResult>('lab', { code: this.editor.getValue() });
      this.pipeline.set({ quest: 'lab', stages: release.stages, canaryPercent: 0 });
      this.result.set(release.checks);
      this.live_.set(release.shipped);
      this.message.set(release.shipped ? 'Your lab is live.' : `${release.stages.find(s => s.status === 'failed')?.name ?? 'The pipeline'} stopped it.`);
      if (release.shipped) void this.live.refresh();
    } catch (e) { this.message.set(explain(e)); } finally { this.busy.set(false); }
  }
}
