import { fileURLToPath } from "node:url";
import ts from "typescript";
import { expect, test } from "vitest";

test("the test TypeScript project includes every standalone test source", () => {
  const configPath = fileURLToPath(new URL("../tsconfig.test.json", import.meta.url));
  const testDirectory = fileURLToPath(new URL(".", import.meta.url));
  const testSources = ts.sys.readDirectory(testDirectory, [".ts"]);
  const project = ts.getParsedCommandLineOfConfigFile(configPath, {}, {
    ...ts.sys,
    onUnRecoverableConfigFileDiagnostic: ({ messageText }) => {
      throw new Error(ts.flattenDiagnosticMessageText(messageText, "\n"));
    },
  });

  expect(testSources).not.toHaveLength(0);
  expect(project?.errors).toEqual([]);
  expect(project?.fileNames).toEqual(expect.arrayContaining(testSources));
});
