# Container image of the contract-gate CLI (TypeScript implementation).
#   docker run --rm -v "$PWD:/work" -w /work ghcr.io/davidpeled/contract-gate api --base git:origin/main:openapi.json --head openapi.json
FROM node:22-alpine AS build
WORKDIR /src
COPY tsconfig.base.json ./
COPY packages/typescript/core ./packages/typescript/core
WORKDIR /src/packages/typescript/core
RUN npm install --no-save --no-package-lock --workspaces=false --no-audit --no-fund \
      graphql@^16.11.0 protobufjs@^7.5.0 yaml@^2.8.0 typescript@~5.9.3 @types/node@^22 \
 && ./node_modules/.bin/tsc -p tsconfig.json
RUN rm -rf node_modules/typescript node_modules/@types node_modules/undici-types

FROM node:22-alpine
RUN apk add --no-cache git && git config --system --add safe.directory '*'
WORKDIR /opt/contract-gate
COPY --from=build /src/packages/typescript/core/dist ./dist
COPY --from=build /src/packages/typescript/core/node_modules ./node_modules
COPY --from=build /src/packages/typescript/core/package.json ./package.json
ENTRYPOINT ["node", "/opt/contract-gate/dist/cli/main.js"]
