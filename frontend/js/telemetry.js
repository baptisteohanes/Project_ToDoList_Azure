// Reports page views, API calls and errors to the Application Insights resource that the API uses.
// Nothing is reported when config.json has no connection string, as in local development.

let client;
let currentView;

/** Removes what is personal: invitation tokens and file names after "?" or "#" in addresses, ids in paths, and emails. */
export const clean = (text) => text
  .replace(/((?:https?:\/)?\/[^\s?#]*)[?#]\S*/g, '$1')
  .replace(/\/[^/\s]*[0-9a-f]{8}-?(?:[0-9a-f]{4}-?){3}[0-9a-f]{12}[^/\s]*/gi, '/{id}')
  .replace(/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, '{email}');

function cleanAll(value) {
  if (typeof value === 'string') return clean(value);
  if (value && typeof value === 'object') {
    for (const key of Object.keys(value)) value[key] = cleanAll(value[key]);
  }
  return value;
}

export function initTelemetry({ insightsConnectionString, apiBaseUrl }) {
  // The script is missing when a content blocker refuses it: the app must work all the same.
  const sdk = globalThis.Microsoft?.ApplicationInsights;
  if (!insightsConnectionString || !sdk) return;

  try {
    const insights = new sdk.ApplicationInsights({
      config: {
        connectionString: insightsConnectionString,
        disableCookiesUsage: true,
        enableUnhandledPromiseRejectionTracking: true,
        // Links each call to the request that the API logs. Microsoft sign-in refuses this header, so only the API gets it.
        enableCorsCorrelation: true,
        correlationHeaderDomains: [new URL(apiBaseUrl, location.origin).host],
        distributedTracingMode: sdk.DistributedTracingModes.W3C,
        // No settings downloaded from Microsoft at run time, and no statistics about the SDK itself (2: disabled).
        extensionConfig: { AppInsightsCfgSyncPlugin: { cfgUrl: '' } },
        featureOptIn: { SdkStats: { mode: 2 }, sdkStats: { mode: 2 } },
      },
    });
    insights.loadAppInsights();
    insights.addTelemetryInitializer((item) => {
      item.tags['ai.cloud.role'] = 'todo-site';
      // Captured errors repeat their message and the address of the page in data.
      for (const part of [item.baseData, item.data, item.ext?.trace]) cleanAll(part);
    });
    client = insights;
  } catch (error) {
    console.error(error);
  }
}

/** Reports that a view is shown, unless it already was. The name must not contain anything typed by a user. */
export function trackView(name, key = name) {
  if (!client || key === currentView) return;
  const first = currentView === undefined;
  currentView = key;
  if (first) {
    client.trackPageView({ name });
    return;
  }

  // Each view starts a new operation; otherwise everything done until the tab is closed would be a single one.
  client.context.telemetryTrace.traceID = crypto.randomUUID().replaceAll('-', '');
  // Without a duration, the load time of the page would be reported again.
  client.trackPageView({ name, properties: { duration: 0 } });
}

export const trackError = (exception) => client?.trackException({ exception });
