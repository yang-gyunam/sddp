FROM node:22.23.5-bookworm-slim AS build
WORKDIR /workspace

COPY package.json package-lock.json tsconfig.base.json ./
COPY packages/ui/package.json packages/ui/
COPY packages/shell/package.json packages/shell/
COPY packages/activities/package.json packages/activities/
COPY packages/web/package.json packages/web/

RUN npm ci
RUN node -e "const {platform, arch} = process; let suffix=''; if (platform === 'linux') { suffix = arch === 'arm' ? 'gnueabihf' : 'gnu'; } else if (platform === 'win32') { suffix = 'msvc'; } const lock = require(process.cwd() + '/package-lock.json'); const pin = (pkg) => { const e = lock.packages['node_modules/' + pkg]; if (!e || !e.version) { throw new Error('no package-lock entry for ' + pkg); } return e.version; }; const variants = [ ['lightningcss', platform, arch, suffix].filter(Boolean).join('-') + '@' + pin('lightningcss'), ['@tailwindcss/oxide', platform, arch, suffix].filter(Boolean).join('-') + '@' + pin('@tailwindcss/oxide') ]; console.log('installing', variants.join(' ')); require('child_process').execSync('npm install --no-save ' + variants.join(' '), {stdio: 'inherit'});"

COPY packages ./packages
COPY scripts ./scripts

ARG VITE_API_URL=""
ARG VITE_API_VERSION="v1"
ARG VITE_ENABLE_DEBUG="false"
ARG VITE_ENABLE_ANALYTICS="false"
ARG VITE_ENABLE_AI_FEATURES="false"
ARG VITE_ENABLE_SPEECH_TO_TEXT="true"
ARG VITE_ENABLE_ARTIFACT_MAINTENANCE="false"
ARG VITE_ENABLE_PROJECT_INTEGRATIONS="false"
ARG VITE_ENABLE_SPEC_SUPPLEMENTARY_TABS="false"
ARG VITE_ENABLE_SYSTEM_CONFIG_AUTHENTICATION="false"
ARG VITE_ENABLE_SYSTEM_CONFIG_PERFORMANCE="false"
ARG VITE_ENABLE_RUNES_TOAST_STORE="false"
ARG VITE_ENABLE_RUNES_PANEL_STORE="false"
ARG VITE_ENABLE_RUNES_TAB_STATE_STORE="false"
ARG VITE_ENABLE_RUNES_COMMAND_STORE="false"
ARG VITE_ENABLE_RUNES_MENU_STORE="false"
ARG VITE_ENABLE_RUNES_SIDE_PANEL_STORE="false"
ARG VITE_ENABLE_RUNES_PANEL_CONTENT_STORE="false"
ARG VITE_ENABLE_RUNES_TABS_STORE="false"
ARG VITE_ENABLE_RUNES_STORE_SHADOW_PARITY="true"
ARG VITE_AUTH_TOKEN_EXPIRY="900"

RUN npm run build

FROM nginx:1.31.10-alpine@sha256:7fc0fb4af7bf006aeb31aea88069976060f8f0a0a86b667126742cc17f4e31ae AS nginx-runtime
RUN apk add --no-cache --upgrade libxml2=2.13.9-r5 zlib=1.4-r0
COPY packages/web/public/licenses/libxml2/2.13.9/LICENSE.txt /usr/share/licenses/libxml2/LICENSE.txt
COPY packages/web/public/licenses/zlib/1.4/LICENSE.txt /usr/share/licenses/zlib/LICENSE.txt

FROM nginx-runtime AS runtime

COPY --from=build /workspace/packages/web/dist /usr/share/nginx/html
COPY packages/web/nginx.conf /etc/nginx/templates/default.conf.template

RUN chown -R nginx:nginx /usr/share/nginx/html && \
    chown -R nginx:nginx /var/cache/nginx && \
    chown -R nginx:nginx /var/log/nginx && \
    touch /var/run/nginx.pid && chown nginx:nginx /var/run/nginx.pid && \
    rm -f /etc/nginx/conf.d/default.conf && \
    chown -R nginx:nginx /etc/nginx/conf.d /etc/nginx/templates

USER nginx

EXPOSE 8080

ENV API_ORIGIN=""
ENV WS_ORIGIN=""
ENV SDDP_WEB_API_TARGET="sddp-api:5001"
ENV SDDP_WEB_TRUSTED_PROXY="127.0.0.1/32"

CMD ["nginx", "-g", "daemon off;"]
