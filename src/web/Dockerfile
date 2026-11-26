# Build context is the repository root:  docker build -f src/web/Dockerfile .
# (The type check includes tests that read tests/shared/date-vectors.json, so the context has to include it.)
FROM node:26-alpine AS build
WORKDIR /repo/src/web
COPY src/web/package.json src/web/package-lock.json ./
RUN npm ci
COPY src/web ./
COPY tests/shared /repo/tests/shared
RUN npm run build

FROM nginx:1.27-alpine
COPY src/web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /repo/src/web/dist /usr/share/nginx/html
EXPOSE 80
