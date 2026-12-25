# README demo

`docs/images/demo.webp` is recorded by a script, not by hand. To record it again, with Docker running and internet access (the page loads its fonts from Google Fonts):

```bash
docs/demo/record.sh
```

The script builds the application from the working tree, starts it with an empty database, plays the story in `record.mjs` with Playwright, overwrites `docs/images/demo.webp`, and removes its containers, volumes and images. It publishes no ports and does not touch a development database.

- **Data.** Only the synthetic texts from [`samples/`](../../samples/README.md), seeded on start.
- **No model is called.** The application runs with its fake providers and without keys. The fake explanation is placeholder text, so the story does not open an explanation.
- **What is not part of the application:** the dark caption strip and the orange ring that marks a tap (`recorder.mjs`).
- `DOCKER_BUILD_FLAGS` is passed to `docker build`; container limits can go into an extra file named in `COMPOSE_FILE`.
