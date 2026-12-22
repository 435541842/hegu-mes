"""Offline checks for the operations calculator."""
import sys
from pathlib import Path
from unittest import TestCase, main

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "ops"))
from capacity import calculate


class Budget(TestCase):
    def test_two_nodes_and_shared_jobs(self):
        plan = calculate(2, 1, 2, 100, 3, 5, 8, 24, 48)
        self.assertEqual(plan["auxiliaryPoolsTotal"], 36)
        self.assertEqual(plan["safeApiCeiling"], 24)
        self.assertEqual(plan["scansPerApi"], 18)
        self.assertTrue(plan["fits"])
        self.assertEqual(plan["unassigned"], 0)

    def test_erp_and_small_database(self):
        plan = calculate(2, 1, 2, 100, 3, 5, 8, 24, 48, 8, True)
        self.assertEqual(plan["unassigned"], -9)
        self.assertFalse(plan["fits"])
        self.assertEqual(plan["scansPerApi"], 16)
        self.assertEqual(calculate(2, 1, 2, 20, 3, 0, 0, 10, 10)["safeApiCeiling"], 0)

    def test_reserve_cannot_consume_whole_pool(self):
        with self.assertRaises(ValueError):
            calculate(2, 2, 2, 100, 3, 10, 5, 10, 8, 10)


if __name__ == "__main__":
    main()
