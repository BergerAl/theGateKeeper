// @ts-check
const { PHASE_DEVELOPMENT_SERVER } = require('next/constants')

// Every page is exported as <route>/index.html (trailingSlash), so nginx serves /admin/
// from admin/index.html without extra routing (nginx/conf/default.conf).
// @ts-ignore
module.exports = (phase, { defaultConfig }) => {
  if (phase === PHASE_DEVELOPMENT_SERVER) {
    // Port 8893 is the backend itself: docker-compose.override.yml, launchSettings.json and .vscode/launch.json use it.
    return {
      env: {
        NEXT_PUBLIC_OIDC_AUTHORITY: "http://localhost:8892/realms/thegatekeeper",
        NEXT_PUBLIC_OIDC_REDIRECT_URI: "http://localhost:3000/",
        // The dev server cannot proxy WebSockets, so SignalR talks to the backend directly
        // (a backend in the Development environment allows http://localhost:3000 via CORS).
        NEXT_PUBLIC_HUB_ORIGIN: "http://localhost:8893",
      },
      devIndicators: false,
      trailingSlash: true,
      async rewrites() {
        return [
          {
            source: '/api/:path*',
            destination: 'http://localhost:8893/api/:path*',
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
