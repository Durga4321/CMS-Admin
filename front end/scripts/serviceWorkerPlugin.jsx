const { readFileSync } = require("node:fs");
const { join } = require("node:path");

module.exports = {
  name: "cms-service-worker",
  apply: "build",
  generateBundle() {
    const source = readFileSync(join(process.cwd(), "scripts", "sw.jsx"));
    this.emitFile({ type: "asset", fileName: "sw.js", source });
  },
};

