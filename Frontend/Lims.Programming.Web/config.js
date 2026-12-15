// Empty = the existing LIMS API on the same origin (or the Netlify /api proxy).
// For direct cross-origin access, set the API's HTTPS origin and configure ProgrammingWeb:AllowedOrigins in C#.
window.LIMS_PROGRAMMING_CONFIG = Object.freeze({ apiBaseUrl: "", requestTimeoutMs: 25000 });
