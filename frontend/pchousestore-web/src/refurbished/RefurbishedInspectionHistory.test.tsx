import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import RefurbishedInspectionHistory from "./RefurbishedInspectionHistory";
import type { RefurbishedUnitDetails } from "./refurbishedUnitApi";

afterEach(() => {
  cleanup();
});

function inspection(
  overrides: Partial<RefurbishedUnitDetails["inspections"][number]> = {},
): RefurbishedUnitDetails["inspections"][number] {
  return {
    id: 100,
    shopId: 7,
    employeeId: 12,
    employeeName: "Alex Employee",
    shopName: "Dublin Central",
    gradeCode: "B",
    functionalTestStatus: "FAILED",
    checklistVersion: "v1",
    requiredItemConfigurationSnapshotJson: JSON.stringify([
      { item_id: "power", name: "Power on", required: true, display_order: 1 },
      { item_id: "screen", name: "Screen", required: false, display_order: 2 },
    ]),
    checklistResultsJson: JSON.stringify([
      {
        item_id: "power",
        name: "Power on",
        required: true,
        display_order: 1,
        result: "FAIL",
        notes: "Does not start",
      },
      {
        item_id: "screen",
        name: "Screen",
        required: false,
        display_order: 2,
        result: "PASS",
        notes: null,
      },
    ]),
    knownCosmeticDefects: "Small scratch on lid",
    missingAccessoriesJson: JSON.stringify([
      { name: "Charger", notes: "Not supplied" },
    ]),
    inspectedAtUtc: "2026-12-28T10:15:00Z",
    notes: "Initial inspection.",
    ...overrides,
  };
}

describe("RefurbishedInspectionHistory", () => {
  it("renders historical inspections with employee, Shop and checklist attribution", () => {
    render(
      <RefurbishedInspectionHistory
        inspections={[
          inspection(),
          inspection({
            id: 101,
            employeeId: 13,
            employeeName: "Morgan Manager",
            shopName: "Cork Central",
            functionalTestStatus: "PASSED",
            checklistVersion: "v2",
            inspectedAtUtc: "2026-12-29T10:15:00Z",
            notes: "Re-inspection completed.",
            checklistResultsJson: JSON.stringify([
              {
                item_id: "power",
                name: "Power on",
                required: true,
                display_order: 1,
                result: "PASS",
                notes: null,
              },
              {
                item_id: "battery",
                name: "Battery health",
                required: true,
                display_order: 2,
                result: "PASS",
                notes: "Within range",
              },
            ]),
            requiredItemConfigurationSnapshotJson: JSON.stringify([
              {
                item_id: "power",
                name: "Power on",
                required: true,
                display_order: 1,
              },
              {
                item_id: "battery",
                name: "Battery health",
                required: true,
                display_order: 2,
              },
            ]),
            missingAccessoriesJson: "[]",
          }),
        ]}
      />,
    );

    const records = screen.getByRole("list", { name: "Inspection records" });
    const entries = within(records).getAllByRole("article");
    expect(entries).toHaveLength(2);
    expect(entries[0]).toHaveTextContent("Morgan Manager");
    expect(entries[0]).toHaveTextContent("Cork Central");
    expect(entries[0]).toHaveTextContent("v2");
    expect(entries[0]).toHaveTextContent("Battery health");
    expect(entries[1]).toHaveTextContent("Alex Employee");
    expect(entries[1]).toHaveTextContent("Dublin Central");
    expect(entries[1]).toHaveTextContent("v1");
    expect(entries[1]).toHaveTextContent("Does not start");
    expect(entries[1]).toHaveTextContent("Charger");
    expect(entries[1]).toHaveTextContent("Small scratch on lid");
  });

  it("keeps checklist configuration and results readable as separate snapshots", () => {
    render(<RefurbishedInspectionHistory inspections={[inspection()]} />);

    expect(
      screen.getByText(/Checklist configuration snapshot/),
    ).toBeInTheDocument();
    expect(screen.getByText(/Recorded checklist results/)).toBeInTheDocument();
    expect(screen.getAllByText("Required").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Optional").length).toBeGreaterThan(0);
    expect(screen.getByText("Fail")).toBeInTheDocument();
    expect(screen.getByText("Pass")).toBeInTheDocument();
  });

  it("preserves malformed snapshot content for inspection instead of dropping evidence", () => {
    render(
      <RefurbishedInspectionHistory
        inspections={[
          inspection({
            checklistResultsJson: "not-json",
            requiredItemConfigurationSnapshotJson: "also-not-json",
          }),
        ]}
      />,
    );

    expect(screen.getByText("not-json")).toBeInTheDocument();
    expect(screen.getByText("also-not-json")).toBeInTheDocument();
  });

  it("does not duplicate the employee identifier in fallback attribution", () => {
    render(
      <RefurbishedInspectionHistory
        inspections={[
          inspection({ employeeId: 44, employeeName: "Employee #44" }),
        ]}
      />,
    );

    expect(screen.getByText("Employee #44")).toBeInTheDocument();
    expect(screen.queryByText("Employee #44 (#44)")).not.toBeInTheDocument();
  });

  it("exposes inspection timestamps semantically and has no mutation controls", () => {
    render(<RefurbishedInspectionHistory inspections={[inspection()]} />);

    const article = screen.getByRole("article", { name: "Inspection 100" });
    expect(article.querySelector("time")).toHaveAttribute(
      "dateTime",
      "2026-12-28T10:15:00Z",
    );
    expect(within(article).queryByRole("button")).not.toBeInTheDocument();
    expect(within(article).queryByRole("link")).not.toBeInTheDocument();
  });

  it("renders a clear empty state when no inspections exist", () => {
    render(<RefurbishedInspectionHistory inspections={[]} />);
    expect(screen.getByText("No inspections recorded.")).toBeInTheDocument();
    expect(
      screen.queryByRole("list", { name: "Inspection records" }),
    ).not.toBeInTheDocument();
  });
});
