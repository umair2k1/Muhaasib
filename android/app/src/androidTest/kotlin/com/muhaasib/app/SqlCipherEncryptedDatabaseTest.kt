package com.muhaasib.app

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.security.AndroidKeyStoreWrappingManager
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.EncryptedPrefsKeyValueVault
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import kotlinx.coroutines.runBlocking
import net.zetetic.database.sqlcipher.SupportOpenHelperFactory
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class SqlCipherEncryptedDatabaseTest {

    private val dbName = "disposable_sqlcipher_verify.db"

    @After
    fun cleanup() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        context.deleteDatabase(dbName)
    }

    @Test
    fun encryptedDatabase_opensWithWrappedDek_andRejectsZeroFilledPassword() = runBlocking {
        val context = ApplicationProvider.getApplicationContext<Context>()
        context.deleteDatabase(dbName)

        val vault = EncryptedPrefsKeyValueVault(context)
        val keyManager = DatabaseKeyManager(vault, AndroidKeyStoreWrappingManager())

        val db = MuhaasibDatabase.createEncrypted(
            context = context,
            databaseKeyManager = keyManager,
            dbName = dbName,
            loadNativeLibrary = { System.loadLibrary("sqlcipher") },
        )
        try {
            db.branchDao().insertAll(
                listOf(BranchEntity("b-enc", "E1", "Encrypted Shop", null, null, "Shop", true, true, true, 1_000L)),
            )
            assertEquals(1, db.branchDao().getActiveBranches().size)
        } finally {
            db.close()
        }

        // Reopening with the wrapped DEK succeeds
        val reopened = MuhaasibDatabase.createEncrypted(
            context = context,
            databaseKeyManager = keyManager,
            dbName = dbName,
            loadNativeLibrary = { System.loadLibrary("sqlcipher") },
        )
        try {
            assertEquals("Encrypted Shop", reopened.branchDao().getActiveBranches().single().name)
        } finally {
            reopened.close()
        }

        // Attempting to open the encrypted file with a zero-filled 32-byte key must fail
        val zeroFactory = SupportOpenHelperFactory(ByteArray(32))
        val wrongKeyDb = Room.databaseBuilder(context, MuhaasibDatabase::class.java, dbName)
            .openHelperFactory(zeroFactory)
            .build()
        var failed = false
        try {
            wrongKeyDb.openHelper.writableDatabase.query("SELECT count(*) FROM branches").close()
        } catch (_: Throwable) {
            failed = true
        } finally {
            runCatching { wrongKeyDb.close() }
        }
        assertTrue("Zero-filled SQLCipher password must fail to open DEK-encrypted database", failed)
    }
}
