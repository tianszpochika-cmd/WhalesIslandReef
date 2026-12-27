import { ArrowLeft, ArrowRight, Expand, RotateCcw, X } from 'lucide-react';
import Image from 'next/image';
import { useRef, useState } from 'react';
import type { Copy } from './copy';

export const studies = ['harbor', 'timber', 'rig'] as const;
export const captures = ['departure', 'boarding', 'promise', 'sailing', 'return'] as const;
export type Frame = typeof studies[number] | typeof captures[number];

export function Artwork({ frame, c, priority = false }: { frame: Frame; c: Copy; priority?: boolean }) {
  const [failed, setFailed] = useState(false);
  if (failed) {
    return <button className="retry" onClick={() => setFailed(false)}><RotateCcw />{c.retry}</button>;
  }
  return <Image unoptimized priority={priority} src={'/media/' + frame + '.png'} alt={c[frame]}
    width={1600} height={900} draggable={false} onError={() => setFailed(true)} />;
}

export function Controls({ index, count, onSelect, c }: {
  index: number; count: number; onSelect: (index: number) => void; c: Copy;
}) {
  return (
    <div className="controls">
      <button className="round" aria-label={c.previous} onClick={() => onSelect((index + count - 1) % count)}>
        <ArrowLeft aria-hidden />
      </button>
      <button className="round" aria-label={c.next} onClick={() => onSelect((index + 1) % count)}>
        <ArrowRight aria-hidden />
      </button>
      <span className="counter" aria-live="polite">
        {String(index + 1).padStart(2, '0')}<i aria-hidden /><span className="sr"> / </span>{String(count).padStart(2, '0')}
      </span>
    </div>
  );
}

export function Zoom({ frames, index, onSelect, c, source, children }: {
  frames: readonly Frame[]; index: number; onSelect: (index: number) => void;
  c: Copy; source: string; children?: React.ReactNode;
}) {
  const modal = useRef<HTMLDialogElement>(null);
  const touchStart = useRef<number | null>(null);
  const frame = frames[index];
  const move = (delta: number) => onSelect((index + delta + frames.length) % frames.length);

  return (
    <>
      <button className="expand" aria-label={c.expand + ' · ' + c[frame]} onClick={() => modal.current?.showModal()}>
        {children}<Expand aria-hidden />
      </button>
      <dialog ref={modal} aria-label={c.expand} className="theater"
        onKeyDown={event => {
          if (event.key === 'ArrowLeft') move(-1);
          if (event.key === 'ArrowRight') move(1);
        }}
        onTouchStart={event => { touchStart.current = event.touches[0].clientX; }}
        onTouchEnd={event => {
          if (touchStart.current === null) return;
          const distance = touchStart.current - event.changedTouches[0].clientX;
          if (Math.abs(distance) > 60) move(Math.sign(distance));
          touchStart.current = null;
        }}
        onClick={event => { if (event.target === modal.current) modal.current.close(); }}>
        <button className="round close" aria-label={c.close} onClick={() => modal.current?.close()}><X aria-hidden /></button>
        <div className="theater-image"><Artwork key={frame} frame={frame} c={c} /></div>
        <div className="theater-bottom">
          <Controls index={index} count={frames.length} onSelect={onSelect} c={c} />
          <span aria-live="polite">{source} · {c[frame]}</span>
        </div>
      </dialog>
    </>
  );
}
