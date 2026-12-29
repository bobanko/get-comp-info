// Optional settings that are not declared in wrangler.jsonc.
interface OptionalEnv {
  // JSON Web Key Set used instead of Cloudflare's public keys (tests only).
  ACCESS_JWKS?: string;
  // Signed-in user for local `wrangler dev`, used only for requests to localhost. Set it in .dev.vars.
  DEV_AUTH_EMAIL?: string;
  // JSON Web Key Set used instead of GitHub's OIDC public keys (tests only).
  GITHUB_OIDC_JWKS?: string;
  // Private GitHub repository whose tag builds may publish «Заявки» (a secret: wrangler secret put ZAYAVKI_REPOSITORY).
  // Not set — nobody may.
  ZAYAVKI_REPOSITORY?: string;
}

interface Env extends OptionalEnv {}

declare namespace Cloudflare {
  interface Env extends OptionalEnv {}
}
