// chagear.top: static pages from ./public, plus SUSpector downloads served from the Comp Info cloud.
// SUSpector releases are published to the Comp Info Worker (GitHub Actions); this Worker reaches it
// through a service binding, so users and the program never need the comp-info subdomain.
const SUSPECTOR_DOWNLOAD = '/download/SUSpector.exe';
const SUSPECTOR_API = '/api/suspector/';

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === SUSPECTOR_DOWNLOAD) return fromCompInfo(env, request, '/api/suspector/download');
    if (url.pathname.startsWith(SUSPECTOR_API)) return fromCompInfo(env, request, url.pathname + url.search);

    // A missing file gets public/404.html with status 404 (not_found_handling in wrangler.jsonc).
    const response = await env.ASSETS.fetch(request);
    if (response.status !== 404) return response;
    return (await lowercaseRedirect(env, request, url)) || response;
  },
};

// Paths on the site are lowercase and Cloudflare matches them case-sensitively, but links with capitals are out
// there (FlashStashBee up to 2026.12.10.1 links to chagear.top/FlashStashBee/): send them to the lowercase page.
async function lowercaseRedirect(env, request, url) {
  if (request.method !== 'GET' && request.method !== 'HEAD') return null;
  const lower = url.pathname.toLowerCase();
  if (lower === url.pathname) return null;
  const target = new URL(lower + url.search, url);
  const probe = await env.ASSETS.fetch(new Request(target, { method: 'HEAD' }));
  if (probe.status === 404) return null;
  return Response.redirect(target.toString(), 301);
}

async function fromCompInfo(env, request, path) {
  if (request.method !== 'GET' && request.method !== 'HEAD') {
    return new Response('Method not allowed', { status: 405, headers: { Allow: 'GET, HEAD' } });
  }
  return env.COMP_INFO.fetch(new Request('https://comp-info.chagear.top' + path, { method: request.method }));
}
