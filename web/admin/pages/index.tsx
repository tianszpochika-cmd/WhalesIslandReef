import { useState } from 'react';
import type { GetServerSideProps } from 'next';
import Head from 'next/head';
import { Lock, ShieldOff, UserRound } from 'lucide-react';
import { identify } from '../server/authorize';
import { syntheticDays } from '../server/samples';
import { Dashboard } from '../ui/dashboard';

type Props =
  | { role: 'operator'; days: ReturnType<typeof syntheticDays> }
  | { role: 'guest' | 'player'; preview: boolean };

export const getServerSideProps: GetServerSideProps<Props> = async ({ req, res, query }) => {
  res.setHeader('Cache-Control', 'private, no-store, max-age=0');
  res.setHeader('Vary', 'Authorization');
  const role = identify(req.headers.authorization);
  // 玩家预览只允许降权。未授权的 SSR 与 Next 数据响应绝不构造统计记录。
  if (role !== 'operator' || query.preview === 'player') {
    const prompt = role === 'guest' && query.login === '1';
    res.statusCode = prompt ? 401 : 403;
    if (prompt) res.setHeader('WWW-Authenticate', 'Basic realm="Whalebone local demo"');
    return { props: { role: role === 'guest' ? 'guest' : 'player', preview: role === 'operator' } };
  }
  return { props: { role, days: syntheticDays() } };
};

function Brand() {
  return (
    <span className="brand">
      <svg aria-hidden viewBox="0 0 48 48" fill="none" stroke="currentColor" strokeWidth="1.1">
        <circle cx="24" cy="24" r="8.5" />
        {[0, 90, 180, 270].map(angle => (
          <g key={angle} transform={'rotate(' + angle + ' 24 24)'}>
            <path d="M20 20 24 2l4 18-4 4z" /><path d="M24 2v22l-4-4z" fill="currentColor" stroke="none" />
          </g>
        ))}
      </svg>
      WHALEBONE
    </span>
  );
}

export default function Operations(props: Props) {
  const [audit, setAudit] = useState(false);
  const authorized = props.role === 'operator';
  return (
    <>
      <Head><title>{authorized ? audit ? '失败审计' : '运营日报' : '访问受限'} · 鲸骨航线</title></Head>
      <header>
        <div className="top">
          <Brand />
          {authorized && (
            <nav>
              <button aria-pressed={!audit} onClick={() => setAudit(false)}>运营日报</button>
              <button aria-pressed={audit} onClick={() => setAudit(true)}>失败审计</button>
            </nav>
          )}
          <span className="mode"><Lock aria-hidden />本地只读 · 合成数据</span>
          {authorized ? (
            <a className="identity" href="/?preview=player" aria-label="运营员，查看玩家视角" title="查看玩家视角">
              <UserRound aria-hidden />运营员
            </a>
          ) : (
            <span className="identity"><UserRound aria-hidden />{props.role === 'player' ? '玩家' : '访客'}</span>
          )}
        </div>
      </header>
      {props.role === 'operator' ? <Dashboard days={props.days} audit={audit} /> : (
        <main className="denied">
          <ShieldOff aria-hidden />
          <h1>访问受限</h1>
          <p>{props.role === 'player' ? '玩家无权查看运营数据。' : '此页面仅供本机运营测试身份查看。'}</p>
          {props.preview ? <a href="/">返回运营日报</a> : props.role === 'guest' && <a href="/?login=1">验证本机运营身份</a>}
        </main>
      )}
    </>
  );
}
