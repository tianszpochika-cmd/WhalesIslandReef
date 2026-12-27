import { useState } from 'react';
import { CalendarDays, ChevronLeft, ChevronRight } from 'lucide-react';
import type { Sample } from '../server/samples';
import { RequestTable } from './request-table';

const format = (value: number) => value.toLocaleString('en-US');

function Summary({ records }: { records: Sample[] }) {
  const total = records.length;
  const failed = records.filter(row => row.status !== 200).length;
  const templates = records.filter(row => row.origin === 'template').length;
  const cloud = records.reduce((sum, item) => sum + (item.source === '云端' ? item.tokens : 0), 0);
  const points = records.reduce((sum, item) => sum + item.points, 0);
  const parts = [
    { label: '正常', count: total - failed - templates, style: 'success' },
    { label: '模板降级', count: templates, style: 'fallback' },
    { label: '拒绝', count: failed, style: 'rejected' },
  ];
  return (
    <section className="summary" aria-label="当天全部请求">
      <dl className="metrics">
        <div><dt>请求总数</dt><dd>{total}</dd></div>
        <div><dt>云端用量</dt><dd>{format(cloud)} <small>tokens</small></dd></div>
        <div><dt>扣减点数</dt><dd>{points}</dd></div>
        <div><dt>拒绝请求</dt><dd>{failed}</dd></div>
      </dl>
      <div className="bar" aria-hidden>
        {parts.map(part => part.count > 0 && <i key={part.label} className={part.style} style={{ flex: part.count }} />)}
      </div>
      <div className="legend">
        {parts.map(part => <span key={part.label} className={part.style}>{part.label} <b>{part.count}</b></span>)}
      </div>
    </section>
  );
}

function label(day: string) {
  const [year, month, date] = day.split('-');
  return year + ' 年 ' + month + ' 月 ' + date + ' 日';
}

export function Dashboard({ days, audit }: { days: Record<string, Sample[]>; audit: boolean }) {
  const dates = Object.keys(days).sort();
  const [index, setIndex] = useState(1);
  const day = dates[index];
  const records = days[day];
  return (
    <main>
      <div className="title">
        <h1>{audit ? '失败审计' : '运营日报'}</h1>
        <div className="days">
          <button aria-label="前一天" disabled={index === 0} onClick={() => setIndex(index - 1)}><ChevronLeft /></button>
          <label className="calendar">
            <CalendarDays aria-hidden />
            {label(day)}
            <select aria-label="统计日期" value={day} onChange={event => setIndex(dates.indexOf(event.target.value))}>
              {dates.map(date => <option value={date} key={date}>{label(date)}</option>)}
            </select>
          </label>
          <button aria-label="后一天" disabled={index === dates.length - 1} onClick={() => setIndex(index + 1)}><ChevronRight /></button>
        </div>
      </div>
      {!audit && <Summary records={records} />}
      <RequestTable key={day + audit} day={day} audit={audit}
        records={audit ? records.filter(item => item.origin !== 'model') : records} />
    </main>
  );
}
