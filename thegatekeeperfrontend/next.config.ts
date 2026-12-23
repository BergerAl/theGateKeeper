// @ts-check
const { PHASE_DEVELOPMENT_SERVER } = require('next/constants')

// Every page is exported as <route>/index.html (trailingSlash), so the ASP.NET static file
// middleware serves /admin/ from admin/index.html without extra routing.
// @ts-ignore
module.exports = (phase, { defaultConfig }) => {
  if (phase === PHASE_DEVELOPMENT_SERVER) {
    return {
      env: {
        NEXT_PUBLIC_OIDC_AUTHORITY: "http://localhost:8892/realms/thegatekeeper",
        NEXT_PUBLIC_OIDC_REDIRECT_URI: "http://localhost:3000/",
        // The dev server cannot proxy WebSockets, so SignalR talks to the backend directly
        // (the Debug backend allows http://localhost:3000 via CORS).
        NEXT_PUBLIC_HUB_ORIGIN: "http://localhost:8891",
      },
      devIndicators: false,
      trailingSlash: true,
      async rewrites() {
        return [
          {
            source: '/api/:path*',
            destination: 'http://localhost:8891/api/:path*',
          },
        ];
      },
    }
  }

  return {
    env: {
      urlPrefix: "",
      NEXT_PUBLIC_OIDC_AUTHORITY: "https://auth.bergeral.me/realms/thegatekeeper",
      NEXT_PUBLIC_OIDC_REDIRECT_URI: "https://bergeral.me/",
    },
    devIndicators: false,
    trailingSlash: true,
    assetPrefix: "",
    output: 'export'
  }
}
