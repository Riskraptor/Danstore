import type { ReactNode } from 'react';
import { Check, CircleDashed, Minus } from 'lucide-react';
import { LogoMark } from '@/components/Logo';
import { WINDOWS_COMPARISON, aheadWord, type Better, type Support } from '@/content/windowsComparison';
import { formatMonth } from '@/content/pageDates';

const cell = 'px-4 py-3 align-top';
// DanStore's column carries a faint accent wash, so the eye can follow it down.
const ours = 'bg-primary/[0.04]';

const Head = ({ first }: { first: string }) => (
  <thead className="bg-muted/70 text-[0.8125rem] text-muted-foreground">
    <tr>
      <th scope="col" className={`${cell} w-[40%] font-medium`}>
        {first}
      </th>
      <th scope="col" className={`${cell} ${ours} font-semibold text-foreground`}>
        <span className="inline-flex flex-wrap items-center gap-x-1.5 gap-y-0.5">
          <LogoMark size={16} />
          DanStore
          <span className="font-normal text-muted-foreground">{WINDOWS_COMPARISON.danStoreVersion}</span>
        </span>
      </th>
      <th scope="col" className={`${cell} font-semibold text-foreground`}>
        Microsoft Store
      </th>
    </tr>
  </thead>
);

interface PhoneRow {
  id: string;
  title: string;
  danStore: ReactNode;
  microsoftStore: ReactNode;
}

/**
 * A table from 640px up; on phones, where three columns leave each one a
 * few words wide, the same rows stacked: what is compared, then the two
 * answers side by side. Only one of the two is ever displayed.
 */
const Table = ({ id, title, rows, children }: { id: string; title: string; rows: PhoneRow[]; children: ReactNode }) => (
  <div>
    <h3 id={id} className="text-base font-semibold text-foreground">
      {title}
    </h3>
    <div className="fluent-card mt-3 hidden overflow-hidden sm:block">
      <div className="overflow-x-auto">
        <table aria-labelledby={id} className="w-full border-collapse text-left text-sm leading-relaxed">
          {children}
        </table>
      </div>
    </div>
    <ul aria-labelledby={id} className="fluent-card mt-3 divide-y divide-border sm:hidden">
      {rows.map((row) => (
        <li key={row.id} className="p-4">
          <p className="text-[0.9375rem] font-medium leading-snug text-foreground">{row.title}</p>
          <dl className="mt-3 grid grid-cols-2 gap-2 text-sm leading-relaxed">
            <div className="rounded-md bg-primary/[0.06] px-3 py-2.5">
              <dt className="flex items-center gap-1.5 text-xs font-medium text-muted-foreground">
                <LogoMark size={12} />
                DanStore {WINDOWS_COMPARISON.danStoreVersion}
              </dt>
              <dd className="mt-1">{row.danStore}</dd>
            </div>
            <div className="rounded-md bg-muted px-3 py-2.5">
              <dt className="text-xs font-medium text-muted-foreground">Microsoft Store</dt>
              <dd className="mt-1">{row.microsoftStore}</dd>
            </div>
          </dl>
        </li>
      ))}
    </ul>
  </div>
);

const SupportAnswer = ({ support }: { support: Support }) => {
  const label = support.label ?? (support.has === 'yes' ? 'Yes' : support.has === 'partly' ? 'Partly' : 'No');
  const Icon = support.has === 'yes' ? Check : support.has === 'partly' ? CircleDashed : Minus;
  return (
    <span className="flex items-start gap-1.5">
      <Icon
        className={`mt-[3px] h-4 w-4 shrink-0 ${support.has === 'yes' ? 'text-success' : support.has === 'partly' ? 'text-warning' : 'text-muted-foreground'}`}
        aria-hidden="true"
      />
      <span>
        <span className={support.has === 'yes' ? 'font-medium text-foreground' : 'text-foreground'}>{label}</span>
        {support.note && <span className="mt-0.5 block text-[0.8125rem] leading-snug text-muted-foreground">{support.note}</span>}
      </span>
    </span>
  );
};

// The result that is ahead is in bold with a plain word after it, "(faster)"
// or "(smaller)" as the row measures: words, not a badge.
const TimingAnswer = ({ value, ahead, word }: { value: string; ahead: boolean; word: string }) => (
  <>
    <span className={ahead ? 'font-semibold text-foreground' : 'text-foreground'}>{value}</span>
    {ahead && <span className="text-muted-foreground"> ({word})</span>}
  </>
);

const isAhead = (better: Better, store: 'danstore' | 'microsoft') => better === store;

/**
 * What each store can do and how long the same tasks took, from
 * src/content/windowsComparison.ts. Rows where the Microsoft Store does
 * better stay in: the table is only worth reading if it is fair.
 */
export const ComparisonTables = () => {
  const { features, timings, method, awaitingNewMeasurements, danStoreVersion, measuredOn } = WINDOWS_COMPARISON;
  return (
    <div className="space-y-10">
      <Table
        id="compare-features-heading"
        title="What you can do"
        rows={features.map((row) => ({
          id: row.id,
          title: row.feature,
          danStore: <SupportAnswer support={row.danStore} />,
          microsoftStore: <SupportAnswer support={row.microsoftStore} />,
        }))}
      >
        <Head first="Feature" />
        <tbody className="divide-y divide-border">
          {features.map((row) => (
            <tr key={row.id}>
              <th scope="row" className={`${cell} font-normal text-foreground`}>
                {row.feature}
              </th>
              <td className={`${cell} ${ours}`}>
                <SupportAnswer support={row.danStore} />
              </td>
              <td className={cell}>
                <SupportAnswer support={row.microsoftStore} />
              </td>
            </tr>
          ))}
        </tbody>
      </Table>

      <Table
        id="compare-timings-heading"
        title="How long things took"
        rows={timings.map((row) => ({
          id: row.id,
          title: row.what,
          danStore: <TimingAnswer value={row.danStore} ahead={isAhead(row.better, 'danstore')} word={aheadWord(row)} />,
          microsoftStore: <TimingAnswer value={row.microsoftStore} ahead={isAhead(row.better, 'microsoft')} word={aheadWord(row)} />,
        }))}
      >
        <Head first="Task" />
        <tbody className="divide-y divide-border">
          {timings.map((row) => (
            <tr key={row.id}>
              <th scope="row" className={`${cell} font-normal text-foreground`}>
                {row.what}
              </th>
              <td className={`${cell} ${ours}`}>
                <TimingAnswer value={row.danStore} ahead={isAhead(row.better, 'danstore')} word={aheadWord(row)} />
              </td>
              <td className={cell}>
                <TimingAnswer value={row.microsoftStore} ahead={isAhead(row.better, 'microsoft')} word={aheadWord(row)} />
              </td>
            </tr>
          ))}
        </tbody>
      </Table>

      <div className="max-w-3xl space-y-2 text-[0.8125rem] leading-relaxed text-muted-foreground">
        <p>
          {method} Tested in {formatMonth(measuredOn)}.
        </p>
        {awaitingNewMeasurements && (
          <p>
            These are the results for DanStore {danStoreVersion}. The latest version will be timed the same way, and this page
            updated with what we find.
          </p>
        )}
      </div>
    </div>
  );
};

export default ComparisonTables;
