import { HttpClient } from '@angular/common/http';
import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Clip } from '../api/api-types';

export const SPEECH_RATES = [1, 0.7] as const;
export type SpeechRate = (typeof SPEECH_RATES)[number];
export const SPEECH_RATE_STORAGE_KEY = 'adaptive-reader.speech-rate';

/** Creates the audio element; replaced in tests, where jsdom cannot play audio. */
export const AUDIO_FACTORY = new InjectionToken<() => HTMLAudioElement>('AUDIO_FACTORY', {
  providedIn: 'root',
  factory: () => () => new Audio(),
});

/** Same normalisation as the server's clip key (MVP_SPEC S13): whitespace collapsed, casing kept. */
export function clipKey(language: string, text: string): string {
  return `${language}|${text.replace(/\s+/g, ' ').trim()}`;
}

/**
 * Plays pronunciation clips (MVP_SPEC S13). The server generates a clip once; this keeps the ids it has seen, so a
 * repeated *Listen* skips even the lookup and the browser's cache serves the audio. Speed is applied here
 * (`playbackRate`), never on the server, so one clip serves both speeds.
 */
@Injectable({ providedIn: 'root' })
export class SpeechPlayer {
  private readonly http = inject(HttpClient);
  private readonly createAudio = inject(AUDIO_FACTORY);
  private readonly clips = new Map<string, string>();
  private audio?: HTMLAudioElement;

  private readonly speed = signal<SpeechRate>(readRate());
  readonly rate = this.speed.asReadonly();

  setRate(rate: SpeechRate): void {
    this.speed.set(rate);
    try {
      localStorage.setItem(SPEECH_RATE_STORAGE_KEY, String(rate));
    } catch {
      // Storage blocked: the choice lasts for the session.
    }
  }

  /** Resolves when playback has started; rejects with the HTTP or media error. */
  async play(language: string, text: string): Promise<void> {
    const key = clipKey(language, text);
    let id = this.clips.get(key);
    if (!id) {
      const clip = await firstValueFrom(this.http.post<Clip>('/api/speech/clips', { language, text }));
      id = clip.id;
      this.clips.set(key, id);
    }

    this.stop();
    const audio = this.createAudio();
    this.audio = audio;
    audio.src = `/api/speech/clips/${id}`;
    audio.playbackRate = this.speed();
    // Slow speech should still sound like the voice, not lower.
    audio.preservesPitch = true;
    await audio.play();
  }

  stop(): void {
    this.audio?.pause();
    this.audio = undefined;
  }
}

function readRate(): SpeechRate {
  try {
    const stored = Number(localStorage.getItem(SPEECH_RATE_STORAGE_KEY));
    return SPEECH_RATES.find((r) => r === stored) ?? 1;
  } catch {
    return 1;
  }
}
