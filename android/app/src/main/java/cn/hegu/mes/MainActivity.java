package cn.hegu.mes;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.*;
import android.print.PrintManager;
import android.provider.MediaStore;
import android.text.InputType;
import android.view.*;
import android.webkit.*;
import android.widget.*;
import java.net.URI;
import java.util.Locale;

public final class MainActivity extends Activity {
    private WebView web;
    private String origin;
    private PermissionRequest stream;
    private ValueCallback<Uri[]> photo;
    private String label;
    private static final int CAMERA=10, CAPTURE=11, BT=12, NOTIFY=13;
    private static final String CHANNEL="tasks";
    private SharedPreferences prefs;
    private boolean pending;
    private int dp(int n){return (int)(n*getResources().getDisplayMetrics().density);}
    private void say(String message){Toast.makeText(this,message,Toast.LENGTH_LONG).show();}

    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        getWindow().setStatusBarColor(Color.rgb(5,90,84));
        prefs=getSharedPreferences("entry",MODE_PRIVATE);
        origin=prefs.getString("origin","");
        if(origin.isEmpty())setup();else open();
    }
    private TextView text(String message,int size,int color){
        TextView v=new TextView(this);v.setText(message);v.setTextSize(size);v.setTextColor(color);
        v.setPadding(0,dp(8),0,dp(10));return v;
    }
    private void setup(){
        LinearLayout panel=new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);panel.setPadding(dp(26),dp(32),dp(26),dp(32));
        panel.setBackgroundColor(0xfff2f7f8);panel.setGravity(Gravity.CENTER_VERTICAL);
        ImageView logo=new ImageView(this);logo.setImageResource(R.drawable.mark);
        panel.addView(logo,dp(54),dp(54));
        panel.addView(text("禾谷 MES",29,0xff103048));
        panel.addView(text("手持终端  ·  "+BuildConfig.VERSION_NAME,15,0xff087469));
        panel.addView(text("请输入管理员提供的本厂入口。连接后，使用本厂签发的一次性激活码。",16,0xff42576a));
        EditText input=new EditText(this);
        input.setHint("https://mes.example.cn");
        input.setHintTextColor(0xff6a8191);input.setTextColor(0xff103048);
        input.setSingleLine();input.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);
        panel.addView(input,-1,dp(60));
        Button connect=new Button(this);
        connect.setText("连接工厂");connect.setTextSize(17);connect.setBackgroundColor(0xff087969);connect.setTextColor(Color.WHITE);
        panel.addView(connect,-1,dp(54));
        panel.addView(text("绑定前请核对域名和端口。更换工厂前须完成离线交账并由管理员停用旧终端。",13,0xff506579));
        setContentView(panel);
        connect.setOnClickListener(v->{
            String url=input.getText().toString().trim();
            try {
                URI u=new URI(url);
                boolean loop="127.0.0.1".equals(u.getHost())||"localhost".equals(u.getHost());
                if(!("https".equals(u.getScheme()) || (BuildConfig.DEBUG && loop && "http".equals(u.getScheme()))) ||
                    u.getHost()==null || u.getUserInfo()!=null || u.getQuery()!=null || u.getFragment()!=null ||
                    !("/".equals(u.getPath())||u.getPath().isEmpty())||u.getPort()>65535||u.getPort()==0)
                    throw new IllegalArgumentException();
                origin=u.getScheme()+"://"+u.getHost().toLowerCase(Locale.ROOT)
                    +(u.getPort()<0||u.getPort()==("https".equals(u.getScheme())?443:80)?"":":"+u.getPort());
                new AlertDialog.Builder(this).setTitle("核对工厂入口").setMessage(origin)
                    .setNegativeButton("返回",null).setPositiveButton("继续",(d,k)->open()).show();
            }catch(Exception e){input.setError("请填写 HTTPS 入口，不含路径、账号或参数");}
        });
    }
    private boolean same(String url){
        if(url==null)return false;
        Uri u=Uri.parse(url);
        return origin.equals(u.getScheme()+"://"+u.getEncodedAuthority());
    }
    @SuppressWarnings("SetJavaScriptEnabled")
    private void open(){
        web=new WebView(this);setContentView(web);
        WebSettings s=web.getSettings();
        s.setDomStorageEnabled(true);s.setJavaScriptEnabled(true);s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);s.setGeolocationEnabled(false);s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setUserAgentString(s.getUserAgentString()+" HeguPDA/"+BuildConfig.VERSION_CODE+
            " HeguModel/"+Build.MODEL.replaceAll("[^A-Za-z0-9_.-]","_"));
        CookieManager.getInstance().setAcceptThirdPartyCookies(web,false);
        web.setWebViewClient(new WebViewClient(){
            @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest req){
                return !same(req.getUrl().toString()) || !"/".equals(req.getUrl().getPath());
            }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest req){
                if(!same(req.getUrl().toString()))return new WebResourceResponse("text/plain","UTF-8",null);
                return null;
            }
            @Override public void onPageFinished(WebView view,String url){
                if(same(url))CookieManager.getInstance().flush();
            }
            @Override public void onReceivedError(WebView view,WebResourceRequest r,WebResourceError err){
                if(!r.isForMainFrame()||isFinishing())return;
                AlertDialog.Builder dialog=new AlertDialog.Builder(MainActivity.this)
                    .setTitle("工厂入口暂不可用").setMessage(origin+"\n请核对厂内网络、证书及服务器。")
                    .setPositiveButton("重试",(d,k)->view.reload());
                if(!prefs.contains("origin"))dialog.setNegativeButton("修改地址",(d,k)->{setup();view.destroy();web=null;});
                dialog.show();
            }
        });
        web.setWebChromeClient(new WebChromeClient(){
            @Override public void onPermissionRequest(PermissionRequest r){
                if(!same(r.getOrigin().toString())||r.getResources().length!=1||
                   !PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(r.getResources()[0]) || stream!=null){r.deny();return;}
                stream=r;camera();
            }
            @Override public void onPermissionRequestCanceled(PermissionRequest r){if(stream==r)stream=null;}
            @Override public boolean onShowFileChooser(WebView view,ValueCallback<Uri[]> cb,FileChooserParams params){
                if(!same(view.getUrl())||!params.isCaptureEnabled())return false;
                if(photo!=null)photo.onReceiveValue(null);
                photo=cb;camera();return true;
            }
            @Override public boolean onJsPrompt(WebView v,String url,String message,String data,JsPromptResult result){
                if(!same(url)||!same(v.getUrl())||!"/".equals(Uri.parse(url).getPath())){result.cancel();return true;}
                result.confirm("");
                if(message.equals("hegu-bound")){
                    prefs.edit().putString("origin",origin).apply();
                    CookieManager.getInstance().flush();
                }else if(message.equals("hegu-notice") && data!=null && data.length()<150)notice(data);
                else if(message.equals("hegu-print") && data!=null && data.length()<100000){
                    label=data;print();
                }else if(message.equals("hegu-slip"))systemPrint();
                return true;
            }
        });
        web.loadUrl(origin+"/#pda");
    }
    private void camera(){
        if(checkSelfPermission(Manifest.permission.CAMERA)!=PackageManager.PERMISSION_GRANTED){
            requestPermissions(new String[]{Manifest.permission.CAMERA},CAMERA);return;
        }
        if(stream!=null){stream.grant(new String[]{PermissionRequest.RESOURCE_VIDEO_CAPTURE});stream=null;return;}
        if(photo==null)return;
        Uri target=PhotoProvider.uri(this);
        PhotoProvider.jpeg(this).delete();
        Intent intent=new Intent(MediaStore.ACTION_IMAGE_CAPTURE).putExtra(MediaStore.EXTRA_OUTPUT,target);
        intent.setClipData(ClipData.newRawUri("现场照片",target));
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
        try{startActivityForResult(intent,CAPTURE);}
        catch(ActivityNotFoundException e){say("未安装相机应用");finishPhoto(false);}
    }
    private void finishPhoto(boolean ok){
        Uri target=PhotoProvider.uri(this);
        revokeUriPermission(target,Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
        if(photo!=null)photo.onReceiveValue(ok && PhotoProvider.jpeg(this).length()>0?new Uri[]{target}:null);
        photo=null;
    }
    @Override public void onActivityResult(int request,int result,Intent intent){
        super.onActivityResult(request,result,intent);
        if(request==CAPTURE)finishPhoto(result==RESULT_OK);
    }
    private void systemPrint(){
        if(web==null)return;
        ((PrintManager)getSystemService(PRINT_SERVICE)).print("禾谷 MES",web.createPrintDocumentAdapter("禾谷 MES"),null);
    }
    private void print(){
        new AlertDialog.Builder(this).setTitle("选择打印方式")
            .setItems(new String[]{"系统打印服务","蓝牙 ESC/POS · 单张样签"},(d,k)->{
                if(k==0){systemPrint();return;}
                if(Build.VERSION.SDK_INT>=31 && checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)!=PackageManager.PERMISSION_GRANTED)
                    requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT},BT);
                else BluetoothLabel.choose(this,label);
            }).show();
    }
    private String message;
    private void notice(String summary){
        if(summary.isEmpty()){getSystemService(NotificationManager.class).cancel(36);return;}
        if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED){
            if(!prefs.getBoolean("asked",false)){
                prefs.edit().putBoolean("asked",true).apply();message=summary;
                requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},NOTIFY);
            }
            return;
        }
        NotificationManager service=getSystemService(NotificationManager.class);
        if(summary.isEmpty()){service.cancel(36);return;}
        service.createNotificationChannel(new NotificationChannel(CHANNEL,"作业待办",NotificationManager.IMPORTANCE_DEFAULT));
        PendingIntent click=PendingIntent.getActivity(this,0,new Intent(this,MainActivity.class)
            .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP|Intent.FLAG_ACTIVITY_SINGLE_TOP),PendingIntent.FLAG_IMMUTABLE);
        service.notify(36,new Notification.Builder(this,CHANNEL).setContentTitle("禾谷 MES · 移动待办")
            .setSmallIcon(R.drawable.mark).setContentText(summary).setAutoCancel(true)
            .setVisibility(Notification.VISIBILITY_PRIVATE).setContentIntent(click).build());
    }
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] result){
        super.onRequestPermissionsResult(request,permissions,result);
        boolean allowed=result.length>0 && result[0]==PackageManager.PERMISSION_GRANTED;
        if(request==CAMERA){
            if(allowed)camera();else{
                if(stream!=null){stream.deny();stream=null;}
                finishPhoto(false);say("相机权限未开启");
            }
        }else if(request==BT && allowed)BluetoothLabel.choose(this,label);
        else if(request==NOTIFY && allowed && message!=null)notice(message);
    }
    @Override public boolean dispatchKeyEvent(KeyEvent e){
        if(web!=null && e.getKeyCode()==KeyEvent.KEYCODE_F8){
            if(e.getAction()==KeyEvent.ACTION_DOWN)web.evaluateJavascript(
                "window.dispatchEvent(new Event('hegu-scanner'))",null);
            return true;
        }
        return super.dispatchKeyEvent(e);
    }
    @Override public void onBackPressed(){
        if(web!=null && same(web.getUrl())){
            web.evaluateJavascript("(function(){let d=document.querySelector('dialog[open]');if(d){if(d.dispatchEvent(new Event('cancel',{cancelable:true})) && d.open)d.close();return true}if(location.hash!=='#pda'){location.hash='pda';return true}return false})()",
                value->{if(!"true".equals(value))moveTaskToBack(true);});
        }else super.onBackPressed();
    }
    @Override protected void onNewIntent(Intent i){super.onNewIntent(i);if(web!=null)web.evaluateJavascript("location.hash='pda'",null);}
    @Override protected void onPause(){super.onPause();CookieManager.getInstance().flush();}
    @Override protected void onDestroy(){if(web!=null)web.destroy();if(!isChangingConfigurations())PhotoProvider.jpeg(this).delete();super.onDestroy();}
}
