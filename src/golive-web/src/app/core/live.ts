import { Injectable, computed, inject, signal } from '@angular/core';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Api } from './api';
import { Session } from './bank';
import { Award, Badge, Game, Heartbeat, LoadPoint, PipelineUpdate, Pulse, QuestSummary, SprintSummary, SystemEvent } from './models';

export interface Toast { id: number; title: string; text: string; kind: 'badge' | 'news' | 'problem' }

/** Everything that changes while the player watches: progress, traffic, releases and news from the internal systems. */
@Injectable({ providedIn: 'root' })
export class Live {
  private readonly api = inject(Api);
  private readonly session = inject(Session);

  readonly game = signal<Game | null>(null);
  readonly offline = signal(false);
  readonly heartbeat = signal<Heartbeat | null>(null);
  readonly pulses = signal<Pulse[]>([]);
  readonly events = signal<SystemEvent[]>([]);
  readonly pipeline = signal<PipelineUpdate | null>(null);
  readonly load = signal<LoadPoint[]>([]);
  /** Goes up when a fault was switched on or off. */
  readonly chaos = signal(0);
  readonly toasts = signal<Toast[]>([]);
  readonly award = signal<{ award: Award; title: string; quest: string } | null>(null);
  /** Features that went live while this page was open. The phone marks them as new until they are opened. */
  readonly fresh = signal<ReadonlySet<string>>(new Set());

  readonly unlocks = computed(() => new Set(this.game()?.unlocks));
  readonly nextTicket = computed(() => this.game()?.sprints.filter(s => s.unlocked).flatMap(s => s.quests).find(q => !q.shipped) ?? null);

  private toastId = 0;

  constructor() {
    void this.refresh();
    const hub = new HubConnectionBuilder().withUrl('/hub').withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => 2000 }).configureLogging(LogLevel.None).build();
    // Handlers must not return a value: SignalR would send it back to the server.
    hub.on('heartbeat', (beat: Heartbeat) => {
      this.heartbeat.set(beat);
      if (beat.pulses.length) this.pulses.update(list => [...list, ...beat.pulses].slice(-60));
      if (beat.events.length) this.events.update(list => [...beat.events, ...list].slice(0, 40));
    });
    hub.on('pipeline', (update: PipelineUpdate) => { this.pipeline.set(update); });
    hub.on('load', (point: LoadPoint) => { this.load.update(points => [...points, point]); });
    hub.on('chaos', () => { this.chaos.update(n => n + 1); });
    hub.on('changed', () => { void this.refresh(); });
    hub.onreconnecting(() => this.offline.set(true));
    hub.onreconnected(() => { this.offline.set(false); this.session.renew(); void this.refresh(); });

    const start = () => void hub.start().then(() => this.offline.set(false)).catch(() => {
      this.offline.set(true);
      setTimeout(() => { if (hub.state === HubConnectionState.Disconnected) start(); }, 2000);
    });
    start();
  }

  async refresh() {
    try { this.game.set(await this.api.get<Game>('game')); } catch { /* The banner about the connection says enough. */ }
  }

  celebrate(award: Award, quest: { id: string; title: string }) {
    this.award.set({ award, title: quest.title, quest: quest.id });
    if (award.first) this.fresh.update(set => new Set(set).add(award.unlocks));
  }

  seen(feature: string) {
    if (this.fresh().has(feature)) this.fresh.update(set => { const next = new Set(set); next.delete(feature); return next; });
  }

  badge(badge: Badge | null | undefined) { if (badge) this.toast(badge.title, badge.how, 'badge'); }

  toast(title: string, text: string, kind: Toast['kind'] = 'news') {
    const id = ++this.toastId;
    this.toasts.update(list => [...list, { id, title, text, kind }].slice(-4));
    setTimeout(() => this.dismiss(id), 6500);
  }

  dismiss(id: number) { this.toasts.update(list => list.filter(t => t.id !== id)); }

  quest(id: string): QuestSummary | undefined { return this.game()?.sprints.flatMap(s => s.quests).find(q => q.id === id); }
  sprintOf(id: string): SprintSummary | undefined { return this.game()?.sprints.find(s => s.quests.some(q => q.id === id)); }
}
