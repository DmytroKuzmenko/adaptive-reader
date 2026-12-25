# The recorder only; the application image is built from the Dockerfile in the repository root.
# The browsers in the image belong to the Playwright version of its tag: change both together.
FROM mcr.microsoft.com/playwright:v1.65.1-noble
WORKDIR /demo
RUN npm install --no-audit --no-fund --no-save playwright@1.65.1 sharp@0.35.6
COPY recorder.mjs record.mjs ./
ENV HOME=/tmp
CMD ["node", "record.mjs"]
