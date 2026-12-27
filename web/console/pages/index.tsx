import { useEffect, useRef, useState } from 'react';
import type { GetServerSideProps } from 'next';
import Head from 'next/head';
import { ChartNoAxesColumnIncreasing, Coins, LogOut, RefreshCw } from 'lucide-react';
import { login, wallet, ReadFailure, type Summary, type Ticket } from '../ui/client';

type Props = { samples: [Ticket, Ticket] | null };
type Status = 'guest' | 'login' | 'loading' | 'ready' | ReadFailure['reason'];

// 只接收同一进程中测试夹具签发的临时合成票据。单独启动 Next 不提供演示身份。
export const getServerSideProps: GetServerSideProps<Props> = async ({ req, res }) => {
  res.setHeader('Cache-Control', 'private, no-store, max-age=0');
  const samples = Reflect.get(req, Symbol.for('whalebone.console.fixtures'));
  if (!samples) { res.statusCode = 403; return { props: { samples: null } }; }
  return { props: { samples: [samples[0], samples[1]].map(auth_ticket => ({ auth_ticket })) as [Ticket, Ticket] } };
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

function Ship() {
  return <img src="/sloop.png" alt="" width="1680" height="944" className="ship" />;
}

function Metric({ points, value }: { points?: boolean; value?: number }) {
  const Icon = points ? Coins : ChartNoAxesColumnIncreasing;
  const length = value?.toString().length ?? 0;
  return (
    <div className="metric">
      <dt><Icon aria-hidden />{points ? '可用点数' : '本月云端用量'}</dt>
      <dd>
        <span className={'value' + (length > 9 ? ' long' : length > 5 ? ' medium' : '')}>
          {value === undefined ? '—' : value.toLocaleString('zh-CN')}
        </span>{' '}{points ? '点' : value === 1 ? 'token' : 'tokens'}
      </dd>
      <dd className="note">{points ? '仅用于本机模拟计量。' :
        value === 0 ? '本月还没有云端用量。' : '本地对话与模板回复不计入此项。'}</dd>
    </div>
  );
}

const warnings = {
  offline: '暂时无法连接，请检查本机服务和网络后重试。',
  invalid: '返回的数据不完整，暂时无法显示。',
  forbidden: '当前账户无权查看此页面。',
  unavailable: '服务暂时不可用，请稍后重试。',
};

export default function Console({ samples }: Props) {
  const [status, setStatus] = useState<Status>('guest');
  const [summary, setSummary] = useState<Summary>();
  const session = useRef<string | null>(null);
  const operation = useRef<AbortController | null>(null);
  const connected = Boolean(session.current);
  const busy = status === 'login' || status === 'loading';
  const warning = status === 'expired' ? '登录已过期，请重新登录。' :
    status in warnings ? warnings[status as keyof typeof warnings] : null;
  useEffect(() => () => operation.current?.abort(), []);

  async function load(ticket?: Ticket) {
    if (operation.current) return;
    const controller = new AbortController();
    operation.current = controller;
    setSummary(undefined);
    try {
      if (ticket) {
        setStatus('login');
        const token = await login(ticket, controller.signal);
        if (controller.signal.aborted) return;
        session.current = token;
      }
      if (!session.current) return;
      setStatus('loading');
      const result = await wallet(session.current, controller.signal);
      if (controller.signal.aborted) return;
      setSummary(result);
      setStatus('ready');
    } catch (error) {
      if (controller.signal.aborted) return;
      const reason = error instanceof ReadFailure ? error.reason : 'unavailable';
      if (reason === 'expired' || reason === 'forbidden') session.current = null;
      setStatus(reason);
    } finally {
      if (operation.current === controller) operation.current = null;
    }
  }

  function leave() {
    operation.current?.abort();
    session.current = null;
    setSummary(undefined);
    setStatus('guest');
    window.location.replace('/');
  }

  return (
    <>
      <Head>
        <title>玩家中心 · 鲸骨航线</title>
        <meta name="viewport" content="width=device-width, initial-scale=1" />
        <link rel="icon" href="data:," />
      </Head>
      <header>
        <div className="nav">
          <Brand />
          <span className="section">玩家中心</span>
          <span className="demo">本机演示</span>
          {connected && <button className="exit" onClick={leave}><LogOut aria-hidden />退出</button>}
        </div>
      </header>
      <main>
        {!connected ? (
          <section className="intro">
            <div>
              <h1>玩家中心</h1>
              {samples ? <>
                <p>选择一个模拟账户，查看可用点数与本月云端用量。</p>
                <p>无需 Steam 账号，不会产生真实费用。</p>
                {warning && <p role="alert">{warning}</p>}
                <div className="actions">
                  {warning ?
                    <button className="primary" onClick={leave}>重新登录</button> :
                    <>
                      <button className="primary" disabled={busy} onClick={() => load(samples[0])}>
                        {busy ? '正在登录…' : '登录演示账户'}
                      </button>
                      <button className="secondary" disabled={busy} onClick={() => load(samples[1])}>体验新账户</button>
                    </>}
                </div>
                <p className="hint">演示入口在一分钟内有效，过期后可重新打开。</p>
              </> : <p role="alert">请通过本机测试脚本启动玩家中心。</p>}
            </div>
            <Ship />
          </section>
        ) : (
          <>
            <div className="heading">
              <h1>账户概览</h1>
              <button className="refresh" disabled={busy} onClick={() => load()}>
                <RefreshCw aria-hidden />{busy ? '读取中…' : warning ? '重试' : '更新'}
              </button>
            </div>
            {warning && <p role="alert">{warning}</p>}
            <dl aria-label="账户用量汇总" aria-live="polite" aria-busy={busy}>
              <Metric points value={summary?.points_balance} />
              <Metric value={summary?.monthly_usage_tokens} />
            </dl>
            <section className="notes">
              <div>
                <h2>用量说明</h2>
                <p>本月用量按 UTC 自然月统计。</p>
                <p>当前仅提供汇总，暂无逐笔明细。</p>
              </div>
              <Ship />
            </section>
          </>
        )}
      </main>
    </>
  );
}
