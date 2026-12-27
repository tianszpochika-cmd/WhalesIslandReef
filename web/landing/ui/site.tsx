import Head from 'next/head';
import Link from 'next/link';
import { useRouter } from 'next/router';
import { useEffect, useRef, useState } from 'react';
import { ArrowRight, Globe, Image as Photo, Menu, X } from 'lucide-react';
import { en, zh, type Copy } from './copy';
import { Artwork, Controls, Zoom, studies, captures, type Frame } from './images';

const sections = ['home', 'voyage', 'gallery', 'progress'] as const;
export type Section = typeof sections[number];

function Star() {
  return (
    <svg aria-hidden viewBox="0 0 48 48" className="star" fill="none" stroke="currentColor" strokeWidth="1.1">
      <circle cx="24" cy="24" r="8.5" />
      {[0, 90, 180, 270].map(angle => (
        <g key={angle} transform={'rotate(' + angle + ' 24 24)'}>
          <path d="M20 20 24 2l4 18-4 4z" />
          <path d="M24 2v22l-4-4z" fill="currentColor" stroke="none" />
        </g>
      ))}
    </svg>
  );
}

function Header({ section, c }: { section: Section; c: Copy }) {
  const [open, setOpen] = useState(false);
  const toggle = useRef<HTMLButtonElement>(null);
  const { asPath, locale } = useRouter();
  const path = section === 'home' ? '/' : '/' + section;
  return (
    <header onKeyDown={e => {
      if (e.key === 'Escape' && open) {
        toggle.current?.focus();
        setOpen(false);
      }
    }}>
      <Link className="wordmark" href="/" onClick={() => setOpen(false)}><Star />WHALEBONE</Link>
      <div className="language">
        <Globe aria-hidden />
        <Link lang="zh-CN" href={asPath || path} locale="zh-CN" aria-current={locale === 'zh-CN' ? 'true' : undefined}
          onClick={() => setOpen(false)}>中文</Link>
        <span aria-hidden>/</span>
        <Link lang="en" href={asPath || path} locale="en" aria-current={locale === 'en' ? 'true' : undefined}
          onClick={() => setOpen(false)}>EN</Link>
      </div>
      <button type="button" ref={toggle} aria-label={open ? c.close : c.menu} className="menu"
        aria-expanded={open} aria-controls="navigation" onClick={() => setOpen(!open)}>
        {open ? <X aria-hidden /> : <Menu aria-hidden />}
      </button>
      <nav id="navigation" className={open ? 'open' : ''} aria-label={c.menu}>
        {sections.map(name => (
          <Link key={name} href={name === 'home' ? '/' : '/' + name} onClick={() => setOpen(false)}
            aria-current={section === name ? 'page' : undefined}>{c[name]}</Link>
        ))}
      </nav>
    </header>
  );
}

function Heading({ children }: { children: string }) {
  return <><h1>{children}</h1><div className="rule" aria-hidden><i /></div></>;
}

function Backdrop({ frame, c }: { frame: Frame; c: Copy }) {
  return (
    <div className="backdrop" style={{ '--frame': 'url(/media/' + frame + '.png)' } as React.CSSProperties}>
      <div className="backdrop-image"><Artwork key={frame} frame={frame} c={c} priority /></div>
      <div className="engraving" aria-hidden><Star /></div>
    </div>
  );
}

function Cover({ c }: { c: Copy }) {
  const [index, setIndex] = useState(0);
  const frame = studies[index];
  return (
    <>
      <Backdrop frame={frame} c={c} />
      <main className="cover">
        <div className="intro">
          <Heading>{c.title}</Heading>
          <p>{c.where}<br />{c.tagline.map(line => <span key={line}>{line}</span>)}</p>
          <div className="actions">
            <Link href="/voyage" className="primary">{c.explore}<ArrowRight aria-hidden /></Link>
            <Link href="/gallery" className="secondary"><Photo aria-hidden />{c.screenshots}</Link>
          </div>
        </div>
        <div className="cover-bottom">
          <Controls index={index} count={studies.length} onSelect={setIndex} c={c} />
          <Zoom frames={studies} index={index} onSelect={setIndex} c={c} source={c.render}>
            <span aria-live="polite">{c.render} · {c[frame]}</span>
          </Zoom>
        </div>
      </main>
    </>
  );
}

function Gallery({ c }: { c: Copy }) {
  const [index, setIndex] = useState(0);
  const frame = captures[index];
  return (
    <main className="gallery">
      <div className="gallery-copy">
        <Heading>{c.gallery}</Heading>
        <p>{c.intro}</p>
        <div className="shot-label" aria-live="polite">
          <small>{c.capture}</small>
          <h2>{c[frame]}</h2>
        </div>
        <Controls index={index} count={captures.length} onSelect={setIndex} c={c} />
      </div>
      <div className="album">
        <div className="current-frame">
          <Artwork key={frame} frame={frame} c={c} priority />
          <Zoom frames={captures} index={index} onSelect={setIndex} c={c} source={c.capture} />
        </div>
        <div className="thumbnails">
          {captures.map((id, i) => (
            <button key={id} onClick={() => setIndex(i)} aria-label={c[id]} aria-pressed={frame === id}>
              <span style={{ backgroundImage: 'url(/media/' + id + '.png)' }} />
            </button>
          ))}
        </div>
      </div>
    </main>
  );
}

function Story({ c, progress }: { c: Copy; progress: boolean }) {
  const entries = progress ? c.notes : c.steps;
  const frame = progress ? 'rig' : 'timber';
  return (
    <>
      <Backdrop frame={frame} c={c} />
      <main className="story">
        <article>
          <Heading>{progress ? c.progress : c.voyage}</Heading>
          {!progress && <p className="overview">{c.overview}</p>}
          <dl>
            {entries.map(([heading, body], i) => (
              <div key={heading}>
                <dt><span aria-hidden>{'0' + (i + 1)}</span>{heading}</dt>
                <dd>{body}</dd>
              </div>
            ))}
          </dl>
          {progress ? <div className="availability"><h2>{c.release}</h2><p>{c.availability}</p></div> :
            <Link href="/progress" className="secondary">{c.readProgress}<ArrowRight aria-hidden /></Link>}
        </article>
        <span className="art-note">{c.render} · {c[frame]}</span>
      </main>
    </>
  );
}

export function Site({ section }: { section: Section }) {
  const { locale } = useRouter();
  const c = locale === 'en' ? en : zh;
  useEffect(() => {
    document.documentElement.lang = locale ?? 'zh-CN';
  }, [locale]);
  return (
    <div className={'site ' + section} lang={locale}>
      <Head>
        <title>{section === 'home' ? c.title + ' · 1675' : c[section] + ' · ' + c.title}</title>
        <meta name="description" content={c.meta} />
        <meta name="robots" content="noindex,nofollow" />
      </Head>
      <Header section={section} c={c} />
      {section === 'home' ? <Cover c={c} /> : section === 'gallery' ? <Gallery c={c} /> :
        <Story c={c} progress={section === 'progress'} />}
    </div>
  );
}
