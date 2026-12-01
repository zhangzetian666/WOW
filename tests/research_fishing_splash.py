"""Offline splash comparison. Inputs: mono 16k float32 PCM decoded with ffmpeg.
No game input, no automatic labeling of unknown live audio as negative.
"""
import argparse, hashlib, json
from pathlib import Path
import numpy as np


def features(samples):
    frames = np.lib.stride_tricks.sliding_window_view(samples, 320)[::160]
    rms = np.sqrt(np.mean(frames ** 2, axis=1))
    power = np.abs(np.fft.rfft(frames * np.hamming(320), 512)) ** 2
    edges = np.ceil(100 * 78 ** (np.arange(17) / 16) * 512 / 16000).astype(int)
    return np.stack([np.log10(np.maximum(1e-30, rms ** 2 * 1e-10) +
        power[:, edges[b]:edges[b + 1]].mean(axis=1)) for b in range(16)], axis=1)


def similarity(signal, template):
    signal = np.lib.stride_tricks.sliding_window_view(signal, 5, axis=0).mean(axis=2)
    template = np.lib.stride_tricks.sliding_window_view(template, 5, axis=0).mean(axis=2)
    windows = np.lib.stride_tricks.sliding_window_view(signal, len(template), axis=0).transpose(0, 2, 1)
    windows = windows - windows.mean(axis=1, keepdims=True)
    template = template - template.mean(axis=0)
    return np.einsum('ntb,tb->n', windows, template) / np.maximum(
        1e-20, np.linalg.norm(windows, axis=(1, 2)) * np.linalg.norm(template))


def peaks(scores, count=5, gap=100):
    scores = scores.copy()
    result = []
    for _ in range(count):
        i = int(scores.argmax())
        if scores[i] < 0:
            break
        result.append(dict(start_s=round(i / 100, 3), score=round(float(scores[i]), 6)))
        scores[max(0, i-gap):i+gap+1] = -2
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['reference', 'comparison', 'live', 'events', 'templates', 'output']:
        parser.add_argument('--' + name, required=True)
    args = parser.parse_args()
    paths = {name: Path(getattr(args, name)) for name in ['reference', 'comparison', 'live']}
    audio = {name: np.fromfile(path, dtype='<f4').astype(float) for name, path in paths.items()}
    for name, samples in audio.items():
        if len(samples) < 320 or not np.isfinite(samples).all():
            raise ValueError('Invalid PCM: ' + name)
    feats = {name: features(samples) for name, samples in audio.items()}
    old = json.loads(Path(args.templates).read_text(encoding='utf-8-sig'))
    rows = []
    for start in [0, 10]:
        for length in [12, 20, 30, 40, 50, 60, 70, 90, 110, 150]:
            template = feats['reference'][start:start+length]
            rows.append(dict(start_s=start/100, duration_s=(length-1)/100+.02,
                comparison=peaks(similarity(feats['comparison'], template), 1),
                live=peaks(similarity(feats['live'], template))))
    # Retain 510 ms of early multi-band evolution, not a 130 ms transient.
    # Longer 0.7-1.5s contexts are studied above, but do not require waiting for their tails.
    candidate = feats['reference'][10:60]
    model = dict(old)
    model['templates'] = [dict(kind='bite', name='splash_single_20261202_early510ms',
        frames=50, values=np.round(candidate.flatten(), 9).tolist())] + [
        t for t in old['templates'] if t['kind'] != 'bite']
    events = []
    for line in Path(args.events).read_text(encoding='utf-8-sig').splitlines()[1:]:
        parts = line.split('\t', 2)
        if len(parts) != 3 or not parts[0].isdigit():
            continue
        if any(key in parts[2] for key in ['pulse', '声音候选', '未确认收获', '失去前台', '等待当前施法']):
            events.append(dict(runtime_ms=int(parts[0]), wav_s=int(parts[1])/48000, text=parts[2]))
    scores = similarity(feats['live'], candidate)
    shaped = lambda f: f-f.mean(axis=1,keepdims=True)
    shape_scores = similarity(shaped(feats['live']), shaped(candidate))
    spectral_checks = {name: dict(
        envelope_peaks=peaks(similarity(feat,candidate)),
        shape_peaks=peaks(similarity(shaped(feat),shaped(candidate))))
        for name,feat in feats.items()}
    old_scores = {t['name']: similarity(feats['live'], np.array(t['values']).reshape(-1,16))
                  for t in old['templates'] if t['kind']=='bite'}
    for event in events:
        if 'pulse Reel' not in event['text']:
            continue
        # Compare completed evidence windows in the preceding 1s, not windows after F.
        end = int(event['wav_s']*100)
        event['new_pre_reel_peak'] = float(np.max(scores[max(0,end-150):max(1,end-50)]))
        event['old_pre_reel_peaks'] = {name: float(np.max(s[max(0,end-112):max(1,end-12)]))
                                     for name,s in old_scores.items()}
    report = dict(inputs={name: dict(sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
        duration_s=len(audio[name])/16000, rms=float(np.sqrt(np.mean(audio[name]**2))))
        for name,path in paths.items()}, comparisons=rows, events=events, spectral_checks=spectral_checks,
        live_shape_qualified_peaks=peaks(np.where(shape_scores>=.50,scores,-2)),
        limitations=['Two user-labeled single-bite clips; window length selection inspected both.',
        'Live record is not independently video-labeled. Unconfirmed loot is not proof of a negative.',
        'Cross-recording matches and replay outcomes are not live catch accuracy.',
        'Live 23-25s match occurred while runtime awaited a cast after foreground loss.'])
    out = Path(args.output)
    out.mkdir(parents=True, exist_ok=True)
    (out/'study.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf8')
    (out/'sound-templates.json').write_text(json.dumps(model,ensure_ascii=False,separators=(',',':')),encoding='utf8')
    print(json.dumps(dict(inputs=report['inputs'],events=events),ensure_ascii=False,indent=2))

if __name__ == '__main__':
    main()
