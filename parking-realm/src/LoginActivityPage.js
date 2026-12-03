import { useEffect, useState } from 'react';
import { getLoginAttempts } from './api/auth';
import { Icon, PageHeader } from './ui';
import './BookingPage.css';

const OUTCOMES = {
  Succeeded: 'Vellykket',
  Failed: 'Mislykket',
  LockedOut: 'Afvist – kontoen er midlertidigt låst',
};

export default function LoginActivityPage() {
  const [attempts, setAttempts] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError('');
    getLoginAttempts({ signal: controller.signal }).then((result) => {
      if (controller.signal.aborted) return;
      if (result.ok) setAttempts(result.data);
      else setError(result.error);
      setLoading(false);
    });
    return () => controller.abort();
  }, [reload]);

  return (
    <section className="booking" aria-label="Loginforsøg">
      <PageHeader eyebrow="Din kontosikkerhed" title="Loginforsøg"
        description="Se de seneste 50 registrerede loginforsøg på din konto. Tidspunkter vises i din lokale tidszone.">
        <button className="btn" type="button" disabled={loading} onClick={() => setReload((value) => value + 1)}>Opdater</button>
      </PageHeader>
      <div className="panel flex items-start gap-4">
        <Icon name="shield" className="h-6 w-6 shrink-0 text-brand-600" />
        <div><h3>Genkender du dine loginforsøg?</h3>
          <p className="mt-2">Kontakt den systemansvarlige, hvis du ikke genkender et forsøg. Listen viser kun forsøg, som systemet kan knytte til din konto.</p>
        </div>
      </div>
      {loading && <p role="status">Henter loginforsøg…</p>}
      {error && <p role="alert" className="register-error">{error}</p>}
      {!loading && !error && attempts.length === 0 && <p className="panel">Der er endnu ingen registrerede loginforsøg på din konto.</p>}
      {!loading && !error && attempts.length > 0 && (
        <div className="panel overflow-x-auto">
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Dine seneste loginforsøg, nyeste først</caption>
            <thead><tr className="border-b border-slate-200">
              <th scope="col" className="px-3 py-4">Tidspunkt</th>
              <th scope="col" className="px-3 py-4">Resultat</th>
              <th scope="col" className="px-3 py-4">IP-adresse</th>
            </tr></thead>
            <tbody>{attempts.map((attempt, index) => (
              <tr key={`${attempt.occurredAt}-${index}`} className="border-b border-slate-100 last:border-0">
                <td className="whitespace-nowrap px-3 py-4"><time dateTime={attempt.occurredAt}>{new Date(attempt.occurredAt).toLocaleString('da-DK')}</time></td>
                <td className={`px-3 py-4 font-medium ${attempt.outcome === 'Succeeded' ? 'text-emerald-700' : 'text-red-700'}`}>{OUTCOMES[attempt.outcome] || 'Afvist'}</td>
                <td className="px-3 py-4 font-mono text-xs">{attempt.ipAddress === 'unknown' ? 'Ukendt' : attempt.ipAddress?.replace(/^::ffff:/i, '')}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </section>
  );
}
