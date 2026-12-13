from unittest import IsolatedAsyncioTestCase
from unittest.mock import Mock, patch

from etabs_mcp import server
from etabs_mcp.etabs_connection import ETABSConnection


class ShutdownTest(IsolatedAsyncioTestCase):
    async def test_shutdown_never_exits_etabs(self):
        for interrupted in (False, True):
            app = Mock()
            conn = ETABSConnection(etabs_object=app, sap_model=Mock(), attached=True)
            with patch.object(server, "get_connection", return_value=conn):
                try:
                    async with server.server_lifespan(server.mcp):
                        if interrupted:
                            raise InterruptedError
                except InterruptedError:
                    self.assertTrue(interrupted)
            app.ApplicationExit.assert_not_called()
            self.assertFalse(conn.attached)
            self.assertIsNone(conn.etabs_object)
            self.assertIsNone(conn.sap_model)
