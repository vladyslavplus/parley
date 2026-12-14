import { describe, expect, it } from "vitest";

import {
  autoMapColumns,
  detectDelimiter,
  parseCsvTable,
  utf8ByteSize,
} from "./parse-csv";

describe("parseCsvTable", () => {
  it("strips a UTF-8 BOM and trims headers and cells", () => {
    const parsed = parseCsvTable(
      "\uFEFF first_name , email \r\n Ada , ada@example.com \r\n",
    );

    expect(parsed.headers).toEqual(["first_name", "email"]);
    expect(parsed.sampleRows).toEqual([["Ada", "ada@example.com"]]);
    expect(parsed.rowCount).toBe(1);
  });

  it.each([
    [",", "first_name,email\nAda,ada@example.com\n"],
    [";", "first_name;email\nAda;ada@example.com\n"],
    ["\t", "first_name\temail\nAda\tada@example.com\n"],
  ] as const)("auto-detects the %j delimiter", (delimiter, csv) => {
    expect(detectDelimiter(csv)).toBe(delimiter);
    const parsed = parseCsvTable(csv);
    expect(parsed.delimiter).toBe(delimiter);
    expect(parsed.headers).toEqual(["first_name", "email"]);
  });

  it("parses quoted fields with embedded commas, newlines and escaped quotes", () => {
    const csv =
      'first_name,email,phone\n"Ada, Lovelace","a""b@example.com","line 1\nline 2"\n';
    const parsed = parseCsvTable(csv);

    expect(parsed.headers).toEqual(["first_name", "email", "phone"]);
    expect(parsed.rowCount).toBe(1);
    expect(parsed.sampleRows[0]).toEqual([
      "Ada, Lovelace",
      'a"b@example.com',
      "line 1\nline 2",
    ]);
  });

  it("skips blank lines before, between and after data rows", () => {
    const csv =
      "\nfirst_name,email\n\nAda,ada@example.com\n   \nGrace,grace@example.com\n\n";
    const parsed = parseCsvTable(csv);

    expect(parsed.headers).toEqual(["first_name", "email"]);
    expect(parsed.rowCount).toBe(2);
    expect(parsed.sampleRows).toEqual([
      ["Ada", "ada@example.com"],
      ["Grace", "grace@example.com"],
    ]);
  });

  it("returns no headers for an empty file and measures UTF-8 bytes", () => {
    expect(parseCsvTable("\uFEFF\n   \n").headers).toEqual([]);
    expect(utf8ByteSize("їжак")).toBe(8);
  });
});

describe("autoMapColumns", () => {
  it("maps contact headers including custom fields", () => {
    const mapping = autoMapColumns(
      ["First Name", "E-mail", "Customer ID", "Score", "Phone"],
      "contacts",
      [{ key: "score", label: "Lead score" }],
    );

    expect(mapping).toEqual({
      first_name: "First Name",
      email: "E-mail",
      phone: "Phone",
      external_ref: "Customer ID",
      "custom_field:score": "Score",
    });
  });

  it("maps Ukrainian contact headers", () => {
    const mapping = autoMapColumns(
      ["Ім'я", "Прізвище", "Телефон", "Місто"],
      "contacts",
    );

    expect(mapping).toEqual({
      first_name: "Ім'я",
      last_name: "Прізвище",
      phone: "Телефон",
      city: "Місто",
    });
  });

  it("maps order headers", () => {
    const mapping = autoMapColumns(
      [
        "Order ID",
        "Order Date",
        "Amount",
        "Quantity",
        "Cancellation",
        "Customer ID",
        "Customer Email",
      ],
      "orders",
    );

    expect(mapping).toEqual({
      external_ref: "Order ID",
      ordered_at: "Order Date",
      total_amount: "Amount",
      line_count: "Quantity",
      is_cancellation: "Cancellation",
      contact_external_ref: "Customer ID",
      contact_email: "Customer Email",
    });
  });

  it("maps a plain email column to the order contact email", () => {
    const mapping = autoMapColumns(
      ["invoice", "date", "total", "email"],
      "orders",
    );

    expect(mapping).toEqual({
      external_ref: "invoice",
      ordered_at: "date",
      total_amount: "total",
      contact_email: "email",
    });
  });
});
