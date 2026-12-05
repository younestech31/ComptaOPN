import { defineConfig } from "vite";
export default defineConfig({
  build: { outDir: "../src/NotaryPro.Web/wwwroot", emptyOutDir: true },
  server: {
    // Arena preview hostnames only, not an unrestricted Host allowlist.
    allowedHosts: [".e2b.app"],
    proxy: {
      "/api": {
        target: process.env.COMPTAOPN_API_TARGET || "http://127.0.0.1:5080",
        changeOrigin: false,
        configure(proxy) {
          proxy.on("error", (_error, _request, response) => {
            if (
              response &&
              !response.headersSent &&
              typeof response.writeHead === "function"
            ) {
              response.writeHead(503, {
                "Content-Type": "application/json",
                "Cache-Control": "no-store",
              });
              response.end(
                JSON.stringify({
                  message:
                    "خادم C# غير متصل. شغّل ASP.NET Core أولاً؛ لا توجد بيانات محاكاة بديلة.",
                }),
              );
            }
          });
        },
      },
    },
  },
});
