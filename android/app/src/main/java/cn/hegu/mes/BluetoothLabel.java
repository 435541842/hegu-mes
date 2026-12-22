package cn.hegu.mes;

import android.annotation.SuppressLint;
import android.app.*;
import android.bluetooth.*;
import android.graphics.*;
import android.os.*;
import android.util.Base64;
import android.widget.Toast;
import org.json.JSONObject;
import java.io.*;
import java.util.*;
import java.util.concurrent.atomic.AtomicBoolean;

// 58 mm ESC/POS, 384 dots. Rasterize in the app so Chinese text does not depend on the printer's code page.
@SuppressLint("MissingPermission")
final class BluetoothLabel {
    private static final AtomicBoolean busy=new AtomicBoolean();
    private static final UUID SPP=UUID.fromString("00001101-0000-1000-8000-00805F9B34FB");
    private static void say(Activity a,String text){a.runOnUiThread(()->Toast.makeText(a,text,Toast.LENGTH_LONG).show());}
    static void choose(Activity a,String data){
        try{
            BluetoothManager m=a.getSystemService(BluetoothManager.class);
            BluetoothAdapter adapter=m==null?null:m.getAdapter();
            if(adapter==null||!adapter.isEnabled()){say(a,"请先开启蓝牙并在系统中配对打印机");return;}
            List<BluetoothDevice> devices=new ArrayList<>(adapter.getBondedDevices());
            if(devices.isEmpty()){say(a,"请先在系统蓝牙设置中配对 ESC/POS 打印机");return;}
            String[] names=new String[devices.size()];
            for(int i=0;i<names.length;i++)names[i]=devices.get(i).getName()+" · "+devices.get(i).getAddress();
            new AlertDialog.Builder(a).setTitle("选择已配对的样签打印机")
                .setItems(names,(dialog,index)->send(a,devices.get(index),data)).show();
        }catch(SecurityException e){say(a,"请允许访问已配对的蓝牙设备");}
    }
    private static void send(Activity a,BluetoothDevice printer,String data){
        if(!busy.compareAndSet(false,true)){say(a,"上一张样签仍在发送");return;}
        new Thread(()->{
            try(BluetoothSocket socket=printer.createRfcommSocketToServiceRecord(SPP)){
                byte[] bytes=raster(new JSONObject(data));
                Handler handler=new Handler(Looper.getMainLooper());
                Runnable stop=()->{try{socket.close();}catch(IOException ignored){}};
                handler.postDelayed(stop,15000);
                try{
                    socket.connect();OutputStream out=socket.getOutputStream();
                    out.write(bytes);out.flush();say(a,"样签已发送，请核实实物。正式打印任务状态未更改");
                }finally{handler.removeCallbacks(stop);}
            }catch(Exception ex){say(a,"未确认打印结果，核实实物后再试");}
            finally{busy.set(false);}
        },"pda-label").start();
    }
    private static byte[] raster(JSONObject label)throws Exception{
        String data=label.getString("qr");
        if(!data.startsWith("data:image/png;base64,"))throw new IOException();
        byte[] png=Base64.decode(data.substring(data.indexOf(',')+1),Base64.DEFAULT);
        BitmapFactory.Options options=new BitmapFactory.Options();options.inJustDecodeBounds=true;
        BitmapFactory.decodeByteArray(png,0,png.length,options);
        if(options.outWidth!=260||options.outHeight!=260)throw new IOException();
        Bitmap qr=BitmapFactory.decodeByteArray(png,0,png.length);
        Bitmap bitmap=Bitmap.createBitmap(384,416,Bitmap.Config.ARGB_8888);
        Canvas c=new Canvas(bitmap);c.drawColor(Color.WHITE);Paint p=new Paint();
        p.setColor(Color.BLACK);p.setTextAlign(Paint.Align.CENTER);p.setTextSize(23);
        c.drawText("禾谷 MES · 样签",192,30,p);
        c.drawBitmap(qr,62,48,null);
        int y=348;
        for(String line:new String[]{label.getString("title"),label.getString("code")}){
            p.setTextSize(22);
            if(p.measureText(line)>368)p.setTextSize(22*368/p.measureText(line));
            if(p.getTextSize()<11)throw new IOException();
            c.drawText(line,192,y,p);y+=36;
        }
        ByteArrayOutputStream out=new ByteArrayOutputStream();
        out.write(new byte[]{27,64,29,118,48,0,48,0,(byte)160,1});
        for(int row=0;row<416;row++)for(int x=0;x<384;x+=8){
            int value=0;
            for(int bit=0;bit<8;bit++)if(Color.red(bitmap.getPixel(x+bit,row))<128)value|=128>>bit;
            out.write(value);
        }
        out.write(new byte[]{10,10,10});return out.toByteArray();
    }
}
