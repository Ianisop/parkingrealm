const API_URL = process.env.REACT_APP_API_URL || 'http://localhost:5198';

export const GENERAL_ERROR = 'Oprettelsen mislykkedes. Prøv igen senere.';
export const LOGIN_INVALID = 'Email eller adgangskode er forkert, eller login er midlertidigt blokeret.';
export const LOGIN_GENERAL_ERROR = 'Login mislykkedes. Prøv igen senere.';
export const LOGOUT_ERROR = 'Log ud mislykkedes. Prøv igen senere.';

// The API answers with English messages; the UI shows Danish ones.
function translateServerError(field, message) {
  if (field === 'email' && /already in use/i.test(message)) return 'Email er allerede i brug.';
  if (field === 'password') return 'Adgangskoden opfylder ikke kravene.';
  return 'Værdien er ugyldig.';
}

export async function register({ email, password, firstName, lastName, phoneNumber }) {
  let response;
  try {
    response = await fetch(`${API_URL}/api/auth/register`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password, firstName, lastName, phoneNumber }),
    });
  } catch {
    return { ok: false, fieldErrors: {}, generalError: GENERAL_ERROR };
  }

  if (response.ok) return { ok: true, fieldErrors: {} };

  if (response.status === 400) {
    const fieldErrors = {};
    try {
      const body = await response.json();
      for (const [field, messages] of Object.entries(body.errors ?? {})) {
        fieldErrors[field] = translateServerError(field, messages[0] ?? '');
      }
    } catch {
      // fall through to the general error below
    }
    if (Object.keys(fieldErrors).length > 0) return { ok: false, fieldErrors };
  }

  return { ok: false, fieldErrors: {}, generalError: GENERAL_ERROR };
}

export async function login({ email, password }) {
  let response;
  try {
    response = await fetch(`${API_URL}/api/auth/login`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      credentials: 'include',
      body: JSON.stringify({ email, password }),
    });
  } catch {
    return { ok: false, fieldErrors: {}, generalError: LOGIN_GENERAL_ERROR };
  }

  if (response.ok) {
    try {
      return { ok: true, fieldErrors: {}, user: await response.json() };
    } catch {
      return { ok: false, fieldErrors: {}, generalError: LOGIN_GENERAL_ERROR };
    }
  }

  if (response.status === 401) {
    return { ok: false, fieldErrors: {}, generalError: LOGIN_INVALID };
  }

  if (response.status === 429) {
    const seconds = Number(response.headers.get('Retry-After'));
    const retryAfterSeconds = Number.isFinite(seconds) && seconds > 0 ? Math.ceil(seconds) : 0;
    return {
      ok: false, fieldErrors: {}, retryAfterSeconds,
      generalError: 'For mange loginforsøg. Vent, og prøv igen senere.',
    };
  }

  if (response.status === 503) {
    return { ok: false, fieldErrors: {}, generalError: 'Login er midlertidigt utilgængeligt. Prøv igen senere.' };
  }

  if (response.status === 400) {
    const fieldErrors = {};
    try {
      const body = await response.json();
      if (body.errors?.email) fieldErrors.email = 'Email mangler.';
      if (body.errors?.password) fieldErrors.password = 'Adgangskode mangler.';
    } catch {
      // fall through to the general error below
    }

    if (Object.keys(fieldErrors).length > 0) return { ok: false, fieldErrors };
  }

  return { ok: false, fieldErrors: {}, generalError: LOGIN_GENERAL_ERROR };
}

export async function getLoginAttempts({ signal } = {}) {
  try {
    const response = await fetch(`${API_URL}/api/auth/login-attempts`, {
      credentials: 'include', cache: 'no-store', signal,
    });
    if (response.status === 401) {
      return { ok: false, error: 'Din session er udløbet. Log ind igen for at se dine loginforsøg.' };
    }
    if (!response.ok) {
      return { ok: false, error: 'Loginforsøg kunne ikke hentes. Prøv igen senere.' };
    }
    const data = await response.json();
    if (!Array.isArray(data)) {
      return { ok: false, error: 'Loginforsøg kunne ikke hentes. Prøv igen senere.' };
    }
    return { ok: true, data };
  } catch {
    return { ok: false, error: 'Loginforsøg kunne ikke hentes. Kontrollér forbindelsen, og prøv igen.' };
  }
}

export const RESET_GENERAL_ERROR = 'Handlingen mislykkedes. Prøv igen senere.';
export const RESET_LINK_INVALID = 'Nulstillingslinket er ugyldigt eller udløbet. Anmod om et nyt link.';

// The API answers the same whether or not the email belongs to an account.
export async function forgotPassword(email) {
  try {
    const response = await fetch(`${API_URL}/api/auth/forgot-password`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email }),
    });
    if (response.ok) return { ok: true };
    if (response.status === 400) return { ok: false, fieldErrors: { email: 'Email er ikke en gyldig emailadresse.' } };
  } catch {
    // fall through to the general error below
  }
  return { ok: false, fieldErrors: {}, generalError: RESET_GENERAL_ERROR };
}

export async function resetPassword({ email, token, newPassword }) {
  let response;
  try {
    response = await fetch(`${API_URL}/api/auth/reset-password`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, token, newPassword }),
    });
  } catch {
    return { ok: false, fieldErrors: {}, generalError: RESET_GENERAL_ERROR };
  }

  if (response.ok) return { ok: true };

  if (response.status === 400) {
    const body = await response.json().catch(() => null);
    if (body?.errors?.password) return { ok: false, fieldErrors: { password: translateServerError('password', '') } };
    return { ok: false, fieldErrors: {}, generalError: RESET_LINK_INVALID };
  }

  return { ok: false, fieldErrors: {}, generalError: RESET_GENERAL_ERROR };
}

// Returns the logged-in user, or null when not logged in or the API cannot be reached.
export async function getCurrentUser() {
  try {
    const response = await fetch(`${API_URL}/api/auth/me`, { credentials: 'include' });
    return response.ok ? await response.json() : null;
  } catch {
    return null;
  }
}

// Ends the session. Network errors and non-2xx responses count as failure.
export async function logout() {
  try {
    const response = await fetch(`${API_URL}/api/auth/logout`, { method: 'POST', credentials: 'include' });
    return { ok: response.ok };
  } catch {
    return { ok: false };
  }
}
