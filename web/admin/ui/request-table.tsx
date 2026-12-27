import { useRef, useState } from 'react';
import { ChevronDown, ChevronLeft, ChevronRight, Search, X } from 'lucide-react';
import type { Sample } from '../server/samples';

const PAGE_SIZE = 6;

function status(item: Sample) {
  if (item.status !== 200) return { style: 'rejected', label: '拒绝 ' + item.status };
  return item.origin === 'template' ? { style: 'fallback', label: '模板降级' } : { style: 'success', label: '正常' };
}

function reason(item: Sample) {
  if (item.status === 402) return '模拟点数余额不足，网关拒绝了请求。没有调用模型或扣减点数。';
  if (item.status === 429) return '模拟请求超过频率限制，网关拒绝了请求。没有调用模型或扣减点数。';
  if (item.origin === 'template') return '模拟模型服务不可用。网关返回中性模板，未扣减点数。';
  return item.source === '本机' ? '本机模型返回有效提议，未扣减云端点数。' : '模拟云端模型返回有效提议，按一次调用扣减一个测试点数。';
}

export function RequestTable({ records, day, audit }: { records: Sample[]; day: string; audit: boolean }) {
  const [query, setQuery] = useState('');
  const [source, setSource] = useState('');
  const [page, setPage] = useState(0);
  const [detail, setDetail] = useState<Sample>();
  const dialog = useRef<HTMLDialogElement>(null);
  const sources = [...new Set(records.map(item => item.source))];
  const filtered = records.filter(item => (!source || item.source === source) && item.id.includes(query.trim().toUpperCase()));
  const pageCount = Math.ceil(filtered.length / PAGE_SIZE);
  const items = filtered.slice(page * PAGE_SIZE, (page + 1) * PAGE_SIZE);
  const heading = audit ? '拒绝与降级记录' : '请求明细';

  return (
    <section className="requests">
      <div className="filters">
        <h2>{heading}</h2>
        <label className="search">
          <Search aria-hidden />
          <input type="search" placeholder="搜索请求编号" aria-label="搜索请求编号" value={query} maxLength={64}
            onChange={event => { setQuery(event.target.value); setPage(0); }} />
        </label>
        <label className="source">
          <select value={source} aria-label="来源" onChange={event => { setSource(event.target.value); setPage(0); }}>
            <option value="">全部来源</option>
            {sources.map(name => <option key={name}>{name}</option>)}
          </select>
          <ChevronDown aria-hidden />
        </label>
      </div>
      <div className="table-body">
        {items.length ? (
          <table aria-label={heading}>
            <thead>
              <tr>
                <th>时间 (UTC)</th><th>请求编号</th><th>来源</th><th>状态</th>
                <th className="numeric">令牌数</th><th className="numeric">扣减点数</th><th aria-label="查看详情" />
              </tr>
            </thead>
            <tbody>
              {items.map(item => {
                const state = status(item);
                return (
                  <tr key={item.id}>
                    <td><time dateTime={day + 'T' + item.time + 'Z'}>{item.time}</time></td>
                    <td><button className="open" aria-label={'查看 ' + item.id + ' 详情'} onClick={() => {
                      setDetail(item);
                      dialog.current?.showModal();
                    }}>{item.id}</button></td>
                    <td>{item.source}</td>
                    <td><span className={state.style}>{state.label}</span></td>
                    <td className="numeric" data-label="令牌数">{item.tokens.toLocaleString('en-US')}</td>
                    <td className="numeric" data-label="扣减点数">{item.points}</td>
                    <td><ChevronRight aria-hidden /></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        ) : (
          <div className="empty" role="status">
            {records.length ? (
              <>
                <p>没有符合条件的请求</p>
                <button onClick={() => { setQuery(''); setSource(''); setPage(0); }}>清除筛选</button>
              </>
            ) : <p>{audit ? '当天没有拒绝或降级记录' : '当天没有请求记录'}</p>}
          </div>
        )}
        <footer>
          <span aria-live="polite">共 {filtered.length} 条</span>
          {pageCount > 0 && (
            <div className="paging">
              <button aria-label="上一页" disabled={page === 0} onClick={() => setPage(page - 1)}><ChevronLeft /></button>
              <span>{page + 1} / {pageCount}</span>
              <button aria-label="下一页" disabled={page + 1 >= pageCount} onClick={() => setPage(page + 1)}><ChevronRight /></button>
            </div>
          )}
        </footer>
      </div>
      <dialog ref={dialog} aria-labelledby="request-title"
        onClick={event => { if (event.target === dialog.current) dialog.current.close(); }}>
        <article>
          <button className="close" aria-label="关闭详情" onClick={() => dialog.current?.close()}><X /></button>
          {detail && (
            <>
              <h2 id="request-title">请求 {detail.id}</h2>
              <p className="detail-time">{day} · {detail.time} UTC</p>
              <dl className="details">
                <div><dt>状态</dt><dd><span className={status(detail).style}>{status(detail).label}</span></dd></div>
                <div><dt>来源</dt><dd>{detail.source}</dd></div>
                <div><dt>令牌数</dt><dd>{detail.tokens.toLocaleString('en-US')}</dd></div>
                <div><dt>扣减点数</dt><dd>{detail.points}</dd></div>
              </dl>
              <p>{reason(detail)}</p>
              <small>本地只读 · 合成数据</small>
            </>
          )}
        </article>
      </dialog>
    </section>
  );
}
