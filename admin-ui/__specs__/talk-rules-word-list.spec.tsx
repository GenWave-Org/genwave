// STORY-582 — The list is on the Talk rules page (SPEC F221.17 · PLAN T830)
//
// BDD specification — Jest. Pending: T830 activates every spec in this file.

import { describe, it } from "@jest/globals";

describe("Feature: The word list on the Talk rules page", () => {
  describe("Scenario: the rule's card", () => {
    it.todo("shows every entry on the list");
    it.todo("shows no list on any other rule's card");
    it.todo("says each form of a word is its own entry");
  });

  describe("Scenario: checking a word that aired", () => {
    it.todo("says how many lines it aired in, of how many, and by how many DJs");
    it.todo("shows the example lines");
  });

  describe("Scenario: adding a word", () => {
    it.todo("shows the new entry without a reload");
  });

  describe("Scenario: removing and putting back a shipped entry", () => {
    it.todo("moves a removed entry to the Removed group");
    it.todo("returns it to the list on Put back");
  });

  describe("Scenario: an entry the server refuses", () => {
    it.todo("shows the server's reason");
    it.todo("leaves the list unchanged");
  });

  describe("Scenario: a save that fails", () => {
    it.todo("puts the list back to how it was");
    it.todo("says the change was not saved");
  });

  describe("Scenario: checking a word nobody used", () => {
    it.todo("says it did not air last week");
  });
});
