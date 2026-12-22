package cn.hegu.mes;

import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import java.io.*;

// Only this temporary JPEG is ever shared, only with the selected camera activity.
public final class PhotoProvider extends ContentProvider {
    static Uri uri(Context c) {return Uri.parse("content://"+c.getPackageName()+".photo/inspection.jpg");}
    static File jpeg(Context c) {return new File(c.getCacheDir(),"inspection.jpg");}
    public boolean onCreate(){return true;}
    public String getType(Uri u){return "image/jpeg";}
    public ParcelFileDescriptor openFile(Uri uri,String mode)throws FileNotFoundException{
        if(!uri(getContext()).equals(uri))throw new FileNotFoundException();
        return ParcelFileDescriptor.open(jpeg(getContext()),ParcelFileDescriptor.parseMode(mode));
    }
    public Cursor query(Uri u,String[] cols,String s,String[] args,String order){return null;}
    public Uri insert(Uri u,ContentValues v){throw new UnsupportedOperationException();}
    public int delete(Uri u,String s,String[] args){throw new UnsupportedOperationException();}
    public int update(Uri u,ContentValues v,String s,String[] args){throw new UnsupportedOperationException();}
}
