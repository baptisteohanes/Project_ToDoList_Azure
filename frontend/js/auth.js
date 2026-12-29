// Sign-in with a Microsoft account through MSAL, or with any name against a local Debug build of the API.
/* global msal */

const devUserKey = 'todo.devUser';
let config;
let client;

/** @returns {Promise<'signedIn' | 'signedOut' | 'notConfigured'>} */
export async function initAuth(appConfig) {
  config = appConfig;
  if (config.auth === 'dev') return sessionStorage.getItem(devUserKey) ? 'signedIn' : 'signedOut';
  if (!config.clientId) return 'notConfigured';

  client = new msal.PublicClientApplication({
    auth: {
      clientId: config.clientId,
      authority: 'https://login.microsoftonline.com/common',
      redirectUri: `${location.origin}/auth.html`,
      postLogoutRedirectUri: `${location.origin}/`,
    },
    cache: { cacheLocation: 'localStorage' },
  });
  await client.initialize();
  const response = await client.handleRedirectPromise();
  const account = response?.account ?? client.getActiveAccount() ?? client.getAllAccounts()[0];
  if (!account) return 'signedOut';
  client.setActiveAccount(account);
  return 'signedIn';
}

export const isDevAuth = () => config.auth === 'dev';

const scopes = () => [`api://${config.clientId}/access_as_user`];

export async function signIn(devName) {
  if (isDevAuth()) {
    sessionStorage.setItem(devUserKey, devName);
    location.reload();
    return;
  }

  await client.loginRedirect({ scopes: scopes(), prompt: 'select_account' });
}

export async function signOut() {
  if (isDevAuth()) {
    sessionStorage.removeItem(devUserKey);
    location.reload();
    return;
  }

  await client.logoutRedirect({ account: client.getActiveAccount() });
}

export async function authorizationHeader() {
  if (isDevAuth()) return `Dev ${encodeURIComponent(sessionStorage.getItem(devUserKey))}`;
  try {
    const { accessToken } = await client.acquireTokenSilent({ scopes: scopes() });
    return `Bearer ${accessToken}`;
  } catch (error) {
    if (!(error instanceof msal.InteractionRequiredAuthError)) throw error;
    await client.acquireTokenRedirect({ scopes: scopes() });
    // The page is navigating to the sign-in page: leave the caller waiting.
    return new Promise(() => {});
  }
}
