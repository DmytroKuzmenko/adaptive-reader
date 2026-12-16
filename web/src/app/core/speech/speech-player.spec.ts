import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AUDIO_FACTORY, SPEECH_RATE_STORAGE_KEY, SpeechPlayer, clipKey } from './speech-player';

interface FakeAudio {
  src: string;
  playbackRate: number;
  preservesPitch: boolean;
  play: ReturnType<typeof vi.fn>;
  pause: ReturnType<typeof vi.fn>;
}

function setup() {
  localStorage.removeItem(SPEECH_RATE_STORAGE_KEY);
  const created: FakeAudio[] = [];
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      {
        provide: AUDIO_FACTORY,
        useValue: () => {
          const audio: FakeAudio = { src: '', playbackRate: 1, preservesPitch: false, play: vi.fn().mockResolvedValue(undefined), pause: vi.fn() };
          created.push(audio);
          return audio as unknown as HTMLAudioElement;
        },
      },
    ],
  });
  return { player: TestBed.inject(SpeechPlayer), http: TestBed.inject(HttpTestingController), created };
}

describe('SpeechPlayer (MVP_SPEC S13)', () => {
  it('creates the clip once and plays it at the chosen speed with the pitch kept', async () => {
    const { player, http, created } = setup();
    player.setRate(0.7);

    const first = player.play('de', 'Guten  Tag');
    const request = http.expectOne('/api/speech/clips');
    expect(request.request.body).toEqual({ language: 'de', text: 'Guten  Tag' });
    request.flush({ id: 'c1', contentType: 'audio/mpeg', cached: false });
    await first;

    expect(created[0]).toMatchObject({ src: '/api/speech/clips/c1', playbackRate: 0.7, preservesPitch: true });

    await player.play('de', ' Guten Tag ');
    http.expectNone('/api/speech/clips');
    expect(created[0].pause).toHaveBeenCalled();
    expect(created[1].src).toBe('/api/speech/clips/c1');
  });

  it('remembers the speed', () => {
    const { player } = setup();
    player.setRate(0.7);

    expect(localStorage.getItem(SPEECH_RATE_STORAGE_KEY)).toBe('0.7');
    expect(player.rate()).toBe(0.7);
  });

  it('rejects when the server cannot make the clip', async () => {
    const { player, http } = setup();

    const playing = player.play('de', 'Hallo');
    http.expectOne('/api/speech/clips').flush({ code: 'speech_unavailable' }, { status: 503, statusText: 'Unavailable' });

    await expect(playing).rejects.toBeTruthy();
  });

  it('keys clips like the server: whitespace collapsed, casing kept', () => {
    expect(clipKey('de', '  guten \n Tag ')).toBe(clipKey('de', 'guten Tag'));
    expect(clipKey('en', 'IT')).not.toBe(clipKey('en', 'it'));
    expect(clipKey('de', 'Tag')).not.toBe(clipKey('en', 'Tag'));
  });
});
