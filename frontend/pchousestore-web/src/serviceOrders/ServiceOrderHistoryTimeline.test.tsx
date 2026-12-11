import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import ServiceOrderHistoryTimeline from "./ServiceOrderHistoryTimeline";
import type { ServiceOrderHistoryEntry } from "./serviceOrderHistoryApi";

afterEach(() => {
  cleanup();
});

function historyEntry(
  overrides: Partial<ServiceOrderHistoryEntry> = {},
): ServiceOrderHistoryEntry {
  return {
    id: 123,
    entryType: "MANUAL_NOTE",
    description: "Part ordered from the supplier.",
    employeeName: "Alex Employee",
    shopName: "Dublin Central",
    createdAtUtc: "2026-12-10T14:30:00Z",
    isContextOnly: false,
    corrections: [],
    ...overrides,
  };
}

describe("ServiceOrderHistoryTimeline", () => {
  it("renders entries in the order supplied by the API with actor, Shop and timestamp", () => {
    render(
      <ServiceOrderHistoryTimeline
        entries={[
          historyEntry(),
          historyEntry({
            id: 122,
            entryType: "SERVICE_ORDER_CREATED",
            description: "Service order created.",
          }),
        ]}
      />,
    );

    const list = screen.getByRole("list", { name: "History entries" });
    const entries = within(list).getAllByRole("article");

    expect(entries).toHaveLength(2);
    expect(entries[0]).toHaveTextContent("Manual Note");
    expect(entries[0]).toHaveTextContent("Part ordered from the supplier.");
    expect(entries[0]).toHaveTextContent("Alex Employee");
    expect(entries[0]).toHaveTextContent("Dublin Central");
    expect(entries[0].querySelector("time")).toHaveAttribute(
      "datetime",
      "2026-12-10T14:30:00Z",
    );
    expect(entries[1]).toHaveTextContent("Service Order Created");
  });

  it("clearly marks entries included only as filter context", () => {
    render(
      <ServiceOrderHistoryTimeline
        entries={[historyEntry({ isContextOnly: true })]}
      />,
    );

    expect(screen.getByText("Context")).toBeInTheDocument();
    expect(screen.getByRole("listitem").getAttribute("data-context-only")).toBe(
      "true",
    );
  });

  it("renders legacy corrections beneath their parent with their own metadata", () => {
    const correction = historyEntry({
      id: 124,
      entryType: "CORRECTION",
      description: "Clarification: the part is expected tomorrow.",
      employeeName: "Morgan Manager",
      createdAtUtc: "2026-12-10T14:35:00Z",
    });

    render(
      <ServiceOrderHistoryTimeline
        entries={[historyEntry({ corrections: [correction] })]}
      />,
    );

    const correctionList = screen.getByRole("list", {
      name: "Corrections to Manual Note",
    });
    expect(correctionList).toContainElement(
      screen.getByText("Clarification: the part is expected tomorrow."),
    );
    expect(
      within(correctionList).getByText("Morgan Manager"),
    ).toBeInTheDocument();
    expect(
      within(correctionList).getByText("Dublin Central"),
    ).toBeInTheDocument();
    expect(within(correctionList).getByText("Correction")).toBeInTheDocument();
  });

  it("renders a useful empty state when the first page has no entries", () => {
    render(<ServiceOrderHistoryTimeline entries={[]} />);

    expect(
      screen.getByText(
        "No history has been recorded for this service order yet.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("list", { name: "History entries" }),
    ).not.toBeInTheDocument();
  });

  it("preserves an unparseable timestamp instead of hiding it", () => {
    render(
      <ServiceOrderHistoryTimeline
        entries={[historyEntry({ createdAtUtc: "not-a-date" })]}
      />,
    );

    expect(screen.getByText("not-a-date")).toBeInTheDocument();
  });
});
