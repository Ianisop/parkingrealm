import { useEffect, useState } from 'react';
import { login } from './api/auth';
import './RegisterPage.css';

const FIELDS = [
  { name: 'email', label: 'Email', type: 'email', autoComplete: 'username' },
  { name: 'password', label: 'Adgangskode', type: 'password', autoComplete: 'current-password' },
];

const EMPTY = { email: '', password: '' };

export default function LoginPage({ onLoggedIn, notice, onForgotPassword }) {
  const [values, setValues] = useState(EMPTY);
  const [errors, setErrors] = useState({});
  const [generalError, setGeneralError] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [retryAfterSeconds, setRetryAfterSeconds] = useState(0);

  useEffect(() => {
    if (retryAfterSeconds <= 0) return;
    const timer = setInterval(() => setRetryAfterSeconds((seconds) => Math.max(0, seconds - 1)), 1000);
    return () => clearInterval(timer);
  }, [retryAfterSeconds]);

  function handleChange(event) {
    const { name, value } = event.target;
    setValues((current) => ({ ...current, [name]: value }));
  }

  async function handleSubmit(event) {
    event.preventDefault();
    if (submitting || retryAfterSeconds > 0) return;
    setGeneralError('');

    const clientErrors = {};
    if (!values.email.trim()) clientErrors.email = 'Email mangler.';
    if (!values.password) clientErrors.password = 'Adgangskode mangler.';
    setErrors(clientErrors);
    if (Object.keys(clientErrors).length > 0) return;

    setSubmitting(true);
    const result = await login({ email: values.email.trim(), password: values.password });
    setSubmitting(false);

    if (result.ok) {
      onLoggedIn(result.user);
      return;
    }

    setErrors(result.fieldErrors);
    setGeneralError(result.generalError ?? '');
    setRetryAfterSeconds(result.retryAfterSeconds ?? 0);
    setValues((current) => ({ ...current, password: '' }));
  }

  return (
    <main className="register">
      <p className="eyebrow mb-3">Godt at se dig igen</p>
      <h1>Log ind</h1>
      <p className="page-description">Din næste parkering starter her. Log ind for at fortsætte.</p>
      <p className="mb-6 text-sm text-slate-500">Af sikkerhedshensyn registrerer vi loginforsøg. Gentagne mislykkede forsøg kan midlertidigt blokere login.</p>

      {notice && (
        <p role="status" className="register-success">
          {notice}
        </p>
      )}
      {generalError && (
        <p role="alert" className="register-error">
          {generalError}
        </p>
      )}

      <form onSubmit={handleSubmit} noValidate>
        {FIELDS.map(({ name, label, type, autoComplete }) => (
          <div className="register-field" key={name}>
            <label htmlFor={name}>{label}</label>
            <input
              id={name}
              name={name}
              type={type}
              autoComplete={autoComplete}
              value={values[name]}
              onChange={handleChange}
              aria-invalid={errors[name] ? 'true' : 'false'}
              aria-describedby={errors[name] ? `${name}-error` : undefined}
            />
            {errors[name] && (
              <p id={`${name}-error`} className="register-error">
                {errors[name]}
              </p>
            )}
          </div>
        ))}
        <button className="btn btn-primary mt-2 w-full" type="submit" disabled={submitting || retryAfterSeconds > 0}>
          {submitting ? 'Logger ind…' : retryAfterSeconds > 0 ? `Prøv igen om ${retryAfterSeconds} sek.` : 'Log ind'}
        </button>
        <button className="mt-4 w-full text-center text-sm font-semibold text-brand-700 hover:text-brand-900" type="button" onClick={onForgotPassword}>
          Glemt adgangskode?
        </button>
      </form>
    </main>
  );
}
