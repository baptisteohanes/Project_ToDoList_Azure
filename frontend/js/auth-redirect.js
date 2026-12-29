// Hands the sign-in response back to the app; see https://aka.ms/msal.js redirect bridge.
msalRedirectBridge.broadcastResponseToMainFrame().catch(() => location.replace('/'));
